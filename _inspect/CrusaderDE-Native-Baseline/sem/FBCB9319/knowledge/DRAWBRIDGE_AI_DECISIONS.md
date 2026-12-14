# Drawbridge AI decision audit [Scope: Vanilla + mod integration]

Native full SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2

# Feature audit: drawbridge decision chain (2026-10-04)

Native full SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. All 115 retained bodies/xrefs were selected by this full hash and decisive prologues checked against installed CrusaderDE.dll. NativeX64 backend SHA-256: 0843DD4C381A3E77DD6D8B51D5CCF95465B3FB49BFDF2980F39A212D774AADB0. Companion evidence/contract files are retained, not disposable scratch.

## Physical chain

739C0 and 69850 establish ordered 5x5 occupancy. Four mapper tables at 2D1A30 + orientation/2*100 select 15 cells. A5E20 animation invokes raise645C0/lower64460 (void(tileManager, buildingId)). Raising requires a moat record69560, sets bit40000000 and record state2 via725A0. Lowering removes that bit/restores record state0 and height0. 725E0 -> D90D0 -> D86F0 rebuilds directions under surface mask4A5014B1; E3B90 invalidates regions. Dirty=pathManager60AD660+6C. E49D0 returns0 for no rebuild or1 after rebuilding, increments +74 revision, resets PCL/connection data (C5040), temporarily closes gates viaC4BF0 while filling from direction grid51890D0, then restores gates. Animation state is not evidence of completed topology.

## Strategic planning and candidate consumption

10C340 ->10B870/10C7C0 ->10D9F0(pointer, mode, slot). Planner resolves active player88E3D70 and raw AI value2E97E94; byte2EA7810 selects177BC-byte player record and owner2EA70DC. It clears seed535EF90 and plan53AD4B0 grids. 10F1F0/10F630 update troops/quotas. D95E0 floods from keep using actual directions/PCL and raised bit weighting; D9190 constructs distance grid5759230. 10F150 writes target region2E97D10/home2E97D14 and component count2E9CA14. 10DF60 scans tiles and fills candidate lists; ordinary unit/building paths can use direct PCL equality, while gate/wall/moat paths include neighboring E2610 queries. Raised moat cells can become work candidates. Hence direction-only late search filtering cannot reproduce the early physical distinction.

115B10 filters/weights candidates;112A00/C80/B90 expand the plan viaE6AE0;1127D0 clears plan cells outside target PCL;112810/D60/EF0 generate approach work. 116000 selects/sorts tribes by action. 1150E0 and1151E0 write state/action+50, epoch+620, index+638, delay+54. Their final delay/spacing parameters are short; 1151E0 third parameter is unused64-bit and forwarded at full width.

117520 ->10AA20 dispatches tribe state. Tactical419 ->113BC0 has an existing Gate owner and is observed through command/search adapters, not a competing detour. States418/41E use113F60/E00 ->EEC80 radius12/30/50 and11B520. Ordinary11A980 may retain target+63C/global+640 and reissue command4 based on remembered positions. New unit candidates require direct PCL equality and fine-coordinate squared distance<250000 before command32; EDF30 radius15 fallback produces37/38, or11B520 patrol movement. A later failed route does not retroactively cancel target choice.

122B40(pointer, tribeId, action) consumes lists per eligible unit, calls selectors110EC0/111060/111330/111620/111960/111AF0/111C00/111D90/111F20, records output (x,y,task tile) at2E76F10 and issues unit commands65/67 plus196280 movement. These can occur without a new group order. Selector return0 means no selected task; nonzero output is read synchronously. Lists are bounded and logged as raw observed rows: membership is not an invented rejection reason.

## Movement and work access

11B520 skips ordinary regions for identical PCLs or Assassin-only117820; otherwise117C70 supplies the fifth mode argument toE2610. Failed regions can reach E9D90/E9FF0 structure/exit checks, not a presumed leader check. E2610 itself also accepts equal regions before gate policy. 11E960 command7 invokes E7F60 if leader PCL nonzero: failure returns early; success chooses a frontier with reachable neighboring region and closest squared Euclidean leader distance, then falls through command6 and nested11B520. Leader PCL0 skips the selector. Output writes and subsequent issued command/context values are separate from actual execution.

## Gate policy and hook ownership [mod integration]

Gate uses validated player context, owner/allied/capturer policy and both early/tactical and late direction/search filters. The bridge test records these roles without publishing a mask. Bridge parent ID can be0; unique same-owner adjacent footprint is only a candidate. Building ID + GlobalId distinguishes reuse. Equal-PCL bridge crossings explain why gate connection filtering alone does not cover the deck.

BugfixesAndQoL owns E2610,F4930,DBC60,DA020,123090,195E30,D9C40 observations; reuse APIShared observer registrations. Gate owns113BC0 and its direction/tactical/capture sites. Mainmod AiWallTargetingFix patches10ECC3..10ECD1 inside10DF60, beyond the diagnostic entry. Canonical local Fixes patches rebuild internalsE4AA3/E4B61/E4DF4 and10F1B3..10F1CE target component logic, beyond entry span10F150..10F164; therefore function outputs with Fixes enabled are effective outputs, not pristine Vanilla. Existing extended component-count behavior must be compared with each active setup. SE attack-evaluation events are diplomatic requests, not the common strategic planner; no suitable event replaces these probes.

## Instrumentation contract and open questions [mod integration]

30 entries are complete instruction spans at least14 bytes, with no known DB xref into their displaced interiors. Full functions and continuation are retained; runtime checks live bytes/backend hash, restricts Absolute, exact length, target, entry/trampoline and pointer slot, then verifies installed patch form. Actual backend copied-byte tests validate the same schema. Ordinary function ABI preserves originals/returns; no context-hook flags assumptions. Published hooks have process lifetime and no teardown.

The passive milestone audit is complete. Still requiring game evidence: earliest divergence in the reproduction; exact internal candidate rejection if list differences are insufficient; ambiguous bridge association; cached target versus fresh decision; topology timing with Fixes; startup event boundary classification; capture cost. No final behavior hook is selected here. Synchronous captures do not claim atomicity across unrelated simulation threads or prove a route uses any observed bridge.

## Reproduction-driven extension: player siege planning

The 18:24:53–18:25:35 session matches 2D250 -> D95E0(target player, CF360 result!=0, 1) -> D9190(110, selected radius or0, attacking keep PCL, attacking player). The strategic10D9F0 had zero calls. The actual common caller is2AE40 ->3C2E0(ctx, playerId), operating1-based player records stride583C, with phase at379D974, target player379D9A8, target tile379D968, targetY379D96C and targetX379D970. Player-resource native origin379AE2C must not be confused with the Extender root pointer's header adjustment. Global88E3D70 is not this invocation's attacker.

3C2E0 phases1..9 include preparation, candidate rebuilding, active attack, access reassessment and retreat. 3BD50 resets ctx+EBA0/EBA4 candidate count/rows, invokes2D250(mode1), weights potential positions, writes the retained target tile/coordinates and prepares formation positions. 2C480 clears the plan grid, invokes2C5A0(ctx,attacker,targetPlayer),1126B0,10DF60(ctx,attacker,targetPlayer),115B10(ctx,targetPlayer,attacker), then112370/1123E0/112200/112450/112190(ctx,1,attacker) andCF020(targetPlayer). 2C5A0 takes the selected tile's signed seed and PCL, its component count, and the target player's keep PCL. Fixes replaces component-count loading at2C5E1..2C5EF; the entry2C5A0..2C5B1 is disjoint. Probe returns/global results with internal Fixes patches are effective function outputs, not pristine Vanilla results.

The five availability helpers write table header+4: 112370/112200/112450/112190 count rows with signed weight<5999 and (reservation==0 or forced);1123E0 tests reservation only. Forced=1 means availability counts do not establish which individual unit will later reserve a row. Weight thresholds differ in the terminal selectors; preserve raw observed headers/rows and do not invent rejection branches from absent rows. Selector return/output task/approach tiles are distinct values.

Player group slots are parallel short IDs379F670 and int GlobalIDs379F8C8, each player offset583C. Installed constants2C8040 (11 pairs) and2C80E0 (11 pairs) prove used ranges including192..199; capture slots0..199 with exact GlobalID checks, never a194-slot guessed limit. 2B080 creates groups410;2B340 creates415;3D260 assigns formation movement via11B520. 3CCD0 moves selected support groups. 3B980 consumes3F7 moat tasks only if the moat availability count is positive. 3CDC0 consumes3FB;3BFA0/3C0A0/3B820 consume3F2 or420 depending AIC/global flags. 3FE50 assigns artillery413/414/3F6 from available tables and support links. 3CE40/3C150/3CAC0 use113F60/F2CB0/retained patrol alternatives then11B520. Retained IDs are checked against recorded GlobalIDs before use. Follow into122B40 selectors, unit commands65/67 and196280 movement; these may bypass a new group-order event. Group movement11B520 skips regions for equal PCL or Assassin-only profile, otherwise passes117C70 mode toE2610 before structure/exit fallbacks. 3B450's access/retreat branches may emit movement, set state8 or keep structure targets. CF360/CF400 accept equal nonzero keep regions without E2610 and otherwise call it with mode0/1. These facts explain why absence of a region callback cannot stand for a positive query.

New entry ABIs:3C2E0/2C480/3BD50 void(pointer,int);2D250/2C5A0 void(pointer,int,int). All five entries were decoded against the installed DLL:15/15/15/17/14 bytes respectively. Complete bodies, continuations, database xrefs and independently decoded direct branch targets have no displaced-interior entry. Existing SE/Fixes/main/Gate owners were searched; only the disjoint2C5E1 internal Fixes hook was found. The installed NativeX64 Absolute backend/copy tests remain required; no Context-hook flags assumptions apply.

New hash-bound data: topology countdown37ED4CC (E49D0); player fields above plus lord/AIC379D0D0 and keep tile379AFB0; target seed2E97EA8/mode2E97EAC; signed-short distance grids5759230 + player*320800*2 + tile*2. Native E49D0 decrements countdown, resets it to200, and returns0 while positive or clean; forced calls set dirty and countdown0 before decrement. A persistent dirty bit alone does not mean a rebuild. Signed int wrap must match native arithmetic. These native data offsets have no independent layout fallback and remain full-hash/module-bound.

Database role confidence for newly inspected functions is candidate. Complete byte-checked dataflow establishes the passive observation contract; names are descriptive derived roles, not a claimed public native API. Runtime uncertainty remains: first differing candidate/selection branch, actual route attribution, relationship between retained tasks and earlier plans, and physical changes from concurrent own moat work. No behavior fix is selected.

## Latest log and focused transport

Latest retained source is BepInEx LogOutput.log, process diagnostic window18:24:53.516..18:25:35.291:27,886,887 bridge bytes/85,978 lines;839,753 traced entries/exits,47,576 captures,61 index builds,37,513 drops. Zero errors/invalid IDs; physical calls raise3/lower2 and actual rebuilds47/5082. Own player1 slaves issue command6 at bridge fields, and subsequent down-state fields differ; do not compare those epochs as terrain-identical A/B evidence. Most trace volume was unit commands and dirty-but-delayed topology captures.

Focused capture now counts all commands/searches numerically, keeps changed group orders, bridge-near changed unit orders and orders inside detailed native decisions, and samples unresolved unscoped commands without a full bridge capture. Ordinary unscoped unit movement remains background, regardless of presumed unit role; this is an explicit coverage boundary. Nearby geometry is a relevance hint, never route evidence. Relevant scopes deduplicate region tuples locally; exact region totals include individual detailed observations. Background region rows are packed32 per record. Important definitions/decisions have a reserved4096-record queue, independent of4096 background records. Output prioritizes important records within64/2ms; any overflow/failure invalidates captured completeness, and pending delivery is separately reported. Native-session crossing emits a boundary rather than applying old inputs to a new session's cells.

Markers distinguish physical call completion, actual topology rebuild, fresh candidate completion, and observed following orders. Prior-plan links are per player and explicitly chronological, not proof of causality. Summary marks missing fresh planning and current generation coverage. Internal rejected branches remain unobserved unless separately audited/instrumented; effective output alone must not be relabeled a pristine native result.

Relevant synchronous cell captures also include the one-tile coordinate ring around each cached footprint: PCL, flags, direction, moat, seed/plan and attacker distance. This observes both sides of lateral deck transitions without a native search. The ring is coordinate/module/span validated; geometric relevance remains separate from actual route attribution.

## Keep-access follow-through evidence

Current full hash FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. Full CF360/CF400 bodies accept equal nonzero signed keep PCL without E2610; differing PCL calls use mode0/1 and argument order attacker,targetKeep,attackerKeep. Inactive-player raw fields accept early; zero active keep PCL rejects. Passed manager +player*583C+12EC54/+12EDA0 are active/keep. 3C2E0 phase4 accepts into6 or rejects into5; phase5 accepts either mode into6; phase6 can fall back to5 after3B450 and both failed modes. D95E0 receives CF360 result via2D250. 2C5A0 global2E97D14 refers to TARGET-player keep PCL. Details and122-function provenance: BRIDGE_DECISION_AUDIT.md in the feature audit folder.

Runtime19:38:07..19:39:47 provides player8 retained target232127 and target-keep31/1/31 with bridge703 raised/down/raised, stable15 moat identities and changing candidate tables. This is evidence of correlated topology/planning changes; differing phases and progressing game prevent an isolated causal claim or selected behavior patch. No route attribution is proven.

## 2026-10-04: assignment repair and numeric capture

The20:35:52.943..20:37:31.132 session has1559559 balanced native calls and32410 command pairs, zero queue overflows and zero ID0 lookups. Three capture failures abort consumer-return assignment evidence. The old raw assignment RVA contained an extra leading6; the correct native RVA is67E8E00. Canonical Unit manager67E8400 + sentinel-array offset65C + Game-ID*490 + public task offset3A4 exactly reproduces the installed122B40 write. Unit IDs remain1-based. AIState at2BC maps to native67E8D18; its65/67 assignments are distinct from AI_LastIssuedTribeCommand at398/native67E8DF4. Installed SHCDESE fields are public UInt32/UInt16/UInt16. Runtime now uses these public fields, verifies GlobalID and isolates each selected unit's capture failure. No new native address or hook is introduced.

At20:37:12.687, player8's unequal keep PCLs109/1 invoke mode0 E2610(targetKeep,attackerKeep): native=effective=109; CF360 accepts and enclosing3C2E0 phase5 becomes6. At20:37:18.959, keep PCLs116/31 invoke modes0 and1: native=effective=0; CF360/CF400 reject and enclosing phase6 becomes5. All63 emitted keep-access observations use unequal-region query branches. This proves the consumed access branch/phase difference, not a route through a particular bridge, and does not test equal-PCL bypass. There is one map session, so no save-identical reload experiment. All26 reservation-linked movement events refer to tasks/approaches outside observed bridge footprints/rings. Bridge703/720/828 footprint moat values are unchanged; four player5 work orders are outside bridge proximity. Missing own work markers do not prove absence.

Trace has6863 records/3546622 bytes including prefixes in98.189seconds. Measured full capture time5856.022ms versus538.476ms in the preceding run; text formatting followed by compiled-regex reparsing was present on every capture. All examined definitions resolve, but final summary reports167 queued records with6799 already delivered; only64 subsequent records appear, leaving104 undelivered. Capture and delivery completeness must both be checked.

Production captures now read reusable numeric arrays, compare numeric keys and format only new physical/planning/state definitions. Immutable dictionary keys are copied only for new definitions. Physical cells use columns tile/pcl/moat/flags/direction (flags hex; directions decimal), first grid*grid rows are occupied fields and remaining rows the immediate coordinate ring described by bounds. Invalid tile raw values remain visible without dereference. Planning columns remain tile/seed/field/distance16; missing distance is not-captured. Definition captureClock is original definition observation; referring operation Clock is its current synchronous observation. Separate interval read/compare/format costs and definition counts are emitted. These timers cover bridge fragments and candidate observations, not all wrapper cost; interval outputBytes excludes logger prefixes.

Unchanged candidate-table references are batched32 per record, preserving parent/rva/slot/definition/plan/phase/count. Exact repetitions coalesce before enqueueing. New planning provenance and reservation changes still produce evidence. Native entry contracts, original-once forwarding, public APIs and owners remain unchanged. Session-end is one immediate bounded record with captureComplete/deliveryComplete and critical/background pending; queued records continue through the existing process-rooted render publisher at64 records/2ms target. Immediate process exit can still leave output pending and must never be described as complete.
## Final verification and installation (2026-10-04 21:14)

Final prescribed elevated build.bat completed with0 warnings/0 errors and24316 Bridge assertions. Existing3830 Gate assertions passed separately. Runtime/project JSON/lifecycle/XAML/permanent-patch checks, real installed members/signatures, CRLF and C# semantic analysis passed. No Script Extender fork changes, public API additions, new native hooks, version changes or README edits.

The exact current native-call population1559559 (1548253 ordinary attacks,9704 topology calls including84 actual rebuilds,1602 less frequent calls) and32410 command pairs is replayed with balanced counters and zero capture failures/overflows. Its offline trace is283157 bytes including a conservative95-byte-per-line logger-prefix allowance. This is a synthetic trace-population regression with fixture field reads, not an in-game volume or latency claim.10000 unchanged numeric fragment publications take2.840ms and emit no extra definitions; this measures comparison/publication, not installed tile reads. The real public assignment getter/state check, per-unit capture exception/reused identity handling, logger failure at immediate session-end and ended-session deactivation are tested.32 copied entry contracts and real production wrapper forwarding preserve the installed Absolute backend's original-once contract.

Final local and installed DLL SHA256 both9FFD2DC85155E2A60DBDD6754BAF9348B6F4B7802E10FD49E3B3734CE0E92045; AssemblyVersion0.1.0.0 and mod0.1.0 unchanged. First successful build log bridge-numeric-build.log is retained; final log bridge-numeric-isolation-build.log covers the later bounded-summary exception guard and complete population replay. In-game budget below1MB/minute, actual capture latency and a complete bridge-relevant following decision remain pending the controlled raised/lowered/raised save comparison.
## 2026-10-04 23:22 decision-chain completion and compact background transport

Frozen evidence: _inspect/EnemyGateBuildingContextAudit/bridge-232200.log, SHA256 5AEF0B8E216C0E42E2E5AE63EB26A34AEC440E7762DFE221E7F0CC37CDCAF9D8. 1695766 balanced native calls;34661 command pairs;zero capture/ID/overflow/reference/reconstruction errors. Bridge capture and delivery are complete; the whole file ends in an unrelated partial UU-ImGUI line. Analyzer now separates bridgeFileComplete/bridgeComplete from fileComplete/complete.

Player8 decision28 consumes CF360 positive103/1, native=effective103, phase5->6. Later root1336380 has the identical retained plan and four group orders/25 unit orders/25 units/52 route observations. Path523, unit1143/g2425970, command1336382/group1336381, crosses703/g2432893 at steps64..66,603/477->605/473, without the candidate parent footprint. Group PCL1/1 bypasses regions. Decision31 after raising consumes negative mode0/1,107/31, phase6->5. Total105 observations have matching decisions and recorded root/group/unit commands;10 are unresolved. No executed deck movement and only one map session. Retained-state linkage is established; save-identical counterfactual causality remains pending.

The renewed full122-function/32-entry Absolute audit matches CURRENT.json and the installed complete Native/NativeX64 hashes; existing27-function stored-path audit remains applicable. JSON/lifecycle/project preflight passes. Lifetime remains static subscriptions/native hooks/Application.onBeforeRender; no plugin teardown, new native hooks, public API, game-member access, Vanilla search, behavior write, version or README change. Native originals remain exactly once. No new assembly members require validation; all existing installed public field/view/publisher contracts remain machine-checked.

Complete no-deck path definitions now use stored-route-background-batch rows: definition/captureClock/originX/originY/length/cursor/flags/substep/decodedX/decodedY/segmentX/segmentY. These paths previously had no packed bytes either; relevant or undecodable paths still retain full original definitions and bytes. Envelope metadata belongs to batch flush; physicalAtCapture is explicitly not recorded for background rows. Decoder reconstructs original numeric fields and does not assign flush physical/topology to their capture. Repeated no-deck observations are exact player totals, not per-binding details or movement evidence. Relevant repetitions retain binding/path IDs and cursor/time ranges. Replacements use unit/global/oldCommand/newCommand/observationClock rows. All batches flush across session boundaries. Critical definitions and route evidence retain priority; background repetition totals use the bounded background queue.

Per-bridge decision-comparison and final comparison-coverage markers identify access observation, target, consumed phase, physical definition and settled topology; route-comparison identifies stored-route state. Expired decisions and old-physical routes cannot satisfy the current-physical coverage marker. Missing controlled reload comparison is explicit. 64-record/2ms drain and session-delivered remain unchanged.

Frozen transport replay:4243980->3396576 bytes including prefixes (847404 saved), preserving all definitions and105 linked observations. This is a serialization regression, not proof of runtime volume or performance. Updated load fixture reproduces1695766 calls/34661 command pairs/93 rebuilds; separate unchanged/background-volume fixture includes prefixes. New graph design in Testmods/EnemyBridgePathTest/DECISION_FIX_DESIGN.md specifies virtual split-components with remapped macro endpoints and Gate authorization. It is not installed; native parent0, physical-closed boundary equivalence, special unit/mode semantics and same-save raised->lowered->raised remain prerequisites.
# Stable bridge execution and virtual reachability audit (2026-10-06)

The current full Native hash remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Frozen bridge-20261006-133913.log hash26AD1EC083B8A65835E77C012ADC5E2E463DEE64AF35DC0D7797AF282C79C4FD
proves stable lowered bridge703/g2432893 (one lower/no raises), player8 positive
CF360102/1, consumed phase4->6, retained four group/25 unit commands and20 actually
executed side-deck crossings.91 units from five AI players enter/exit in364
movement observations.535 stored-route observations/511 retained-state links must
not be counted as535 orders or positive access proofs.

Supplemental42 complete function bodies, installed decoding, byte hashes and xrefs:
_inspect/EnemyGateBuildingContextAudit/bridge-virtual-evidence.txt and contracts.json.
107160's seed exception is nonzero signed-short record ID, signed kind>4 and !=15;
only AL is meaningful. E49D0 is ordered packed flood over320800 tiles, not a rectangular
or strongly-connected-components replacement. D86F0 includes height/occupancy and
diagonal corner rules. The49 observed local direction bytes match raised state after
cutting all incident deck transitions; this establishes no full-map NoRoute result.
E2610's three-endpoint macro search excludes type1 for mode0, permits it for mode1;
its second pass admits closed records and signals structure-required at60AD6F8.
Parent native ID0 remains unresolved; geometry is no authorization proof.
The A5E20 rendering lookup B9330 scans C0270 perimeter/type45/alive-state2,
ignores the passed player and writes no parent association.6C3B0's mapped unit
presence controls automatic raising independently of a gate owner's permission.
Installed public permissions are534-entry native prefix with incorrect89 per-class
stride versus native90. Do not use per-class public slices to validate virtual
permissions. See the retained English author report; no Extender fork edit.

One stable raised same-save counterrun remains. No behavior hook/virtual policy is
published. Full-map alternative routes, endpoint remapping and parent authorization
remain Unknown until validated. The latest passive transport uses numeric native
frames and shared command-context definitions with exact offline reconstruction.


## 2026-10-06 raised counterrun and shadow implementation

Frozen bridge-20261006-155247.log has9941535 bytes and SHA256
D0DE38D7BEA5C0FDD41CDCE44D8557106598236930805038F0CCA5FC06098CBC.
The exact byte boundary matters: a new BepInEx header was appended directly to
the torn final Bridge row. Cutting by whole lines loses that fragment and falsely
reports file completeness. Capture is complete:2500812 balanced native calls,
40729 paired commands, no capture/ID/queue/reference failures. At session end53
critical+14 background rows remain; no delivery marker exists. Both delivery and
Bridge file completeness are false, while complete earlier chains remain valid.

Player8 starts from the same entry plan4/0/1/224222/543/489. Lowered uses
D95E0(1,1,1), target225464 and4->6; raised usesD95E0(1,0,1), target232127,
negative modes0/1 and4->5, then remains5. No stored deck route or actual crossing
was captured in the raised run. Early transient openings and the player5 positive
5->6 decision are excluded from the settled player8 comparison. This completes
the requested counterrun; another general raised replay is unnecessary.

Installed SE2.13.0, local85ab962b342c18f663da830570884a25b85116d0, current Native
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2, unchanged
NativeX64 backend0843DD4C381A3E77DD6D8B51D5CCF95465B3FB49BFDF2980F39A212D774AADB0.
The122-function and42-function audits/32 entries have been renewed. The89/90,
534/540 warning remains; no completeness or new permission claim follows from
this update. Current byte gate-state fields are reconstructed as low|high<<8.

VirtualBridgeMap owns copied packed components, edges, coordinates, flags and
signed107160 special-record inputs. The read-only core follows directed edges,
removes candidate deck vertices, keeps actual macro A/B endpoints and preserves
the two E2610 passes. Important correction: the first-pass comparison at context
+record*0x204+0x2028 is record class+4, not an independent closed flag; class1 is
excluded in mode0 and is a structure-required second-pass connection in mode1.
No live native structure-required flag or visit table is modified.

Runtime capture occurs only in the existing successful E49D0 post, with matching
pre/post dirty/revision and identity checks. It is throttled to at most one capture
per second. Spawn/delete, physical change, capture, ownership/identity/alliance
change, incomplete publication and session replacement invalidate inputs. Queries
compare keep access, completed target choice and formation endpoints. Group/target
mode hypotheses are explicitly marked; they are not observed native group modes.
CF's actual macro query order is target-component to attacker-component, while
the shadow evaluates movement from attacker tile to target tile. Pure managed
jobs run in64-node steps under an intended1ms render budget, separately from the
existing64-record/2ms output budget. Queues are bounded32; rejected and cancelled
jobs and interval capture/compute costs are explicit. No Vanilla search is added.

This is a geometric shadow, not a validated exact replacement for E49D0. Seed
predicate data are copied and tested, but complete closed-state relabelling and
all orientation/height exceptions have not yet been compared on a full map.
ComponentC has no public exact tile field: it can use an unchanged component
anchor, but an affected third component makes a negative result Unknown. Invalid
subject globals do likewise. Geometric NoRoute remains conditional. Cut policies,
unresolved parent authorization, missing Gate snapshot and unobserved group/unit
mode permissions yield policy Unknown. No behavioral result is installed.

The pure core covers alternative routes, directed asymmetry, diagonal packed
coordinates, class/mode/access eligibility, second-pass structure status, exact
third endpoints, unknown inputs and signed seed exceptions. Live full-map parity
will be assessed from shadow output; synthetic grid tests are not that evidence.

Native output uses bounded16-row packets with each original37-field row envelope
and numeric zero runs. Definitions and per-operation metadata remain recoverable.
Both frozen logs round-trip with identical native fields, decision/route/movement
chains and completeness: prefix-inclusive bytes4765869->4339452 (lowered),
7052551->5974835 (raised). Active-run volume still exceeds1MB/min. The separate
unchanged production fixture falls to53139 bytes over113.069s (about0.028MB/min).
This is a fixture measurement, not proof of quiet in-game runtime cost.

## Shadow validation and installation (2026-10-06 16:53)

The final elevated build.bat ran once and completed with zero warnings/errors.
Local and installed EnemyBridgePathTest.dll SHA256 both equal
3353B181AF4D28991637E9829AA6A7FCFEA1BED3469DA1D4F05E6FBDF36C61B6.
The retained transcript is _inspect/EnemyGateBuildingContextAudit/bridge-shadow-build.log.
Bridge tests passed37885 assertions; the Gate compatibility suite passed3840.
Analyzer completeness, both frozen counterruns, lossless native batches, local
boundary and previous decision/route regressions passed. Installed public view,
layout, lifecycle, JSON, CRLF and workspace permanent-hook checks passed.

Every queued shadow query has a unique definition, including two modes of one
operation. Repeated observations reference it; session cancellation lists its
pending definitions. Calculation exceptions deliver Unknown. The analyzer reports
shadow inputs/results/cancelled/pending independently of Bridge delivery and
validates result/reference definitions. No behavior decision has changed.

Remaining acceptance is explicit: no full-map in-game shadow result has yet been
measured. Geometric deck-cut results are hypotheses; a cut policy remains Unknown
until complete closed-state topology, macro endpoint and authorization parity is
proven. The evidence establishes the planning difference but does not yet make
this geometric model an authoritative replacement. Active trace volume remains
above1MB/min; the lower background fixture result does not claim otherwise.
The next focused run can reuse the known save to inspect virtual-shadow output;
another broad raised baseline comparison is unnecessary.
## 2026-10-06 native installation failure and repair

Frozen bridge-20261006-202236.log:59587638 bytes, SHA256
2265CFEA8D18ED975FAC1C74B4245E4D01B08ADD2060BBEC75BA7C899C41332D.
The20:22:36.457..20:24:41.505 session delivered37258 matching command pairs
and a complete Bridge delivery marker. The final non-Bridge SE line is torn.
There are no Native hooks/calls, coherent captures or shadow queries; balanced0/0
and event captureComplete do not establish Native coverage. Bridge703 lowers,
then all15 deck fields belong to PCL1. Bridge trace704197 bytes is not a valid
full Native diagnostic volume benchmark. AI Build Diagnose Test contributes
55959965 bytes to the59587638-byte file. Duplicate plugins were removed by the
user; only the canonical Bridge DLL remains in the plugin search path.

The copied live-body replay with actual V2 and installed NativeX64 reproduces
attack-phases displacement57 instead of15. Fixes enabled its two inline patches
at3C30F (18 displaced bytes) and3C3D9 (36 bytes). The first stub pointer in the
failed run was0x00007FFDC7716490. Its inline bytes90 64 71 C7 FD 7F 00 00 include
a spurious FS-prefixed JNO when scanned as code: branch from function+0x36 to
function entry. The backend widens its prologue to include this data branch.
This is an ASLR-dependent parsing artifact, not a genuine incoming Vanilla edge.
The canonical full122-function/32-entry and42-function topology audits were
renewed against the unchanged Native and backend hashes before this repair.

Only attack-phases now uses scanLimit15. Its full baseline function has no incoming
interior edges into this straight-line prefix. The trampoline resumes at3C2EF.
Before preparation the entire1753-byte live body must match the immutable load-time
snapshot except the two audited Fixes windows, each exactlyFF25/zero displacement,
a nonzero eight-byte pointer and NOP tail. Unknown modifications fail closed.
This does not relax scheme, displaced count, target, pointer-slot, entry or
trampoline checks. The installed backend test also validates the bounded hook
before/after Enable on a private copy. No game function or Fixes hook is executed
by the reproduction; existing V2/V3 original-call fixtures retain ABI/return tests.

Preparation failure releases only unpublished candidates after checking both the
publicationStarted guard and every hook's uninstalled state. Enable starts the
permanent publication boundary; no failure beyond it rolls back code. Detailed
contract errors report expected/actual fields and phase. Startup logs the loaded
managed DLL path/hash, and the first durable render publisher emits readiness.
Native counters for the current map reset independently of process totals, so
old-map calls cannot establish new-map coverage. The analyzer separates event
capture, Native installation/calls, coherent shadow capture/results and delivery.
Unknown shadow results remain explicit; this repair activates no behavior policy.

Prebuild checks:37895 Bridge assertions,3840 Gate assertions, frozen unavailable,
positive/negative planning, route, topology and lossless transport regressions,
installed snapshot/public members, JSON/lifecycle, permanent hooks and CRLF pass.

Installation20:43:55: the single elevated build.bat completed with zero warnings/errors.
Installed and local DLL SHA256 both 3F24297AFC201783DCC775DBCCBE18B9BE4EF31AA6323C60EBAAE54F18D9E651.
Transcript: _inspect/EnemyGateBuildingContextAudit/bridge-native-repair-build.log.
A new game start is still required to confirm installation in the real process
and obtain the first coherent shadow comparison. Version and README are unchanged.


## 2026-10-06: controlled shadow inputs and offline artifacts

Frozen process: bridge-20261006-204752.log, 4,924,654 bytes, SHA256
463A8978B48BFE188947EA2481432B1938B20B366A75A887280BAC56DAA4C1C3.
It is selected by the BepInEx process boundary, not by the newest appended process.
The regression retains 1,136,667 completed Native calls, 23,246 paired commands,
31 coherent captures and 171 shadow results (74 Reachable, 13 NoRoute, 84 Unknown).
All 171 effective policies remain Unknown. Player8 has 25 units with observed
entry and exit. Query676422/definition96 returns geometric NoRoute after cutting
45 tiles across three bridges, whereas CF returns positive. This is not a validated
negative: query direction differed and no uncut control existed. Capture is complete;
90 queued records and the missing delivery marker make delivery incomplete.

The full122-function decision audit and42-function topology audit were renewed
against the entire installed Native hash. E2610 is a component query: equality
returns the component (including zero), otherwise it expands from destination,
first excluding class1, then with class1. Mode0 excludes class1 entirely; mode2
excludes other classes. Eligibility is active==1, enabled!=0 and native team access
or nonzero building capturer. CF360/CF400 pass target keep component as current,
attacker keep component as destination, modes0/1. The copied component control
reproduces boolean reachability only, not the exact next-component return or
native counters/structure flags. Raw component control and Gate-filtered directed
tile geometry are separate evidence bases. Gate ownership/capture restrictions
remain in the geometric adapter; Gate policy publication is frozen per request.
No new native entry, incoming edge, ABI, backend or hook owner is introduced.

Each request runs six controlled geometric variants on one immutable capture:
uncut/only703/all-hostile in attacker-to-target and target-to-attacker directions.
CF comparison uses its observed mode and direction. Group modes remain hypotheses.
A CF cut interpretation is blocked unless the raw macro boolean and the uncut
native-direction tile result both match the observed CF boolean; a direction's
uncut path must also be reachable. This is conditional diagnostic parity, not
permission to change AI behavior. Unresolved actual endpoints, notably componentC,
never obtain a physical endpoint from an arbitrary PCL anchor. A positive known
alternative remains a witness; unresolved transitions prevent negative proof.
Parent geometry and the Gate permission-table coverage warning remain unresolved.

Every successful E49D0 rebuild now attempts a coherent snapshot without the
one-second throttle. Dirty/revision/identity checks remain. Coordinate arrays are
shared only after comparing all800 native row starts and all320,800 packed row
coordinates; X is exactly tile-rowStart[Y]. Other live topology grids are copied.
The map adopts only these already-owned immutable arrays, avoiding a second copy.
A valid input/policy is retained for its historical request even if publication
changes later. Missing input at the decision, dirty topology, changed identities/
roles/alliances and a policy already stale at capture have distinct markers.
Map end cancels pending calculations explicitly; it does not discard file output.

At most two schema1 binary input artifacts are selected per map: the first valid
player8 keep check and a player8 group proven relevant by stored deck-route evidence.
The latter retains its original Pre input, group identity, planning root, decision
and phase where actually linked; a coalesced source query is separately identified.
The files contain copied grids, signed special records, all consumed connection
members including raw third components, building/unit globals, owner/capturer and
alliance inputs, bridge identities/decks/parent authorization, query parameters and
the complete immutable player-specific Gate direction mask. Unknown input stays
explicit. No path search or native function is called by the producer or replay.

The permanent render publisher writes at most one64-KiB block per render and aims
at2ms including lazy encoding/hashing and IO. This is a soft time target, not a hard
filesystem latency guarantee. Files live under BepInEx/diagnostics/EnemyBridgePathTest/
<UTC capture instance>/, outside the plugin directory removed by build.bat.
Only after footer/payload SHA256, close and rename from .partial to .bin is the full
file hash/completion emitted. Session-delivered waits for pending artifacts. Failed
artifact status and log/file delivery are evaluated independently. Abrupt process
exit cannot finish either queue. Do not analyze .partial files.

Offline validation: _inspect/EnemyGateBuildingContextAudit/bridge-artifact-analysis.py
<absolute .bin path> --replay. It validates schema/extents/footer/hash and invokes
the PolicyTests --replay mode, which reconstructs inputs and uses production
Prepare/Pump rather than a separate graph implementation. Versioned inputs permit
further core tests without restarting the game. Completion records alone do not
prove that an artifact exists intact; the offline decoder verifies its bytes.

Player8 strategic references remain explicit; other repeated shadow references are
batched with exact repeat counts and explicitly summarized intermediate parents.
All Native/event counters and existing relevant route chains remain. The64-record/
2ms log drain and bounded queue remain. Existing quiet-volume regressions are not
a live-volume claim for this new full-shadow build; the previous active trace was
3,276,971 bytes in47.271s. Live capture/compute/output cost and volume still require
the next targeted run. No behavior policy, public API, SE fork, version or README
is changed. Test next with a permanently lowered bridge and closed gatehouse, then
end the map and await both artifact completion and session-delivered before exit.


Build/installation 2026-10-06 21:30:20: the prescribed elevated build.bat ran once successfully, with zero warnings/errors. Bridge assertions: 38012; Gate assertions: 3840; all seven frozen log/transport/topology regressions passed. Installed and local DLL SHA256: 3CBEC1AC3B0FDBF6542B67FEC3DD773D4D2BAEE821CD84C3E99308E2674E44F5. Native SHA256 was rechecked unchanged after installation. Build transcript: _inspect/EnemyGateBuildingContextAudit/bridge-shadow-controls-build.log. Binary fixture integrity and replay were independently checked by the Python decoder and production C# adapter. The real uncut/cut comparison and live costs remain pending the next targeted game run.


## 2026-10-07: independently verified A/B endpoints and offline parity

Frozen process: bridge-20261006-235642.log (5,108,252 bytes), SHA256
A6DD8FB7EE22F4F144F0FA1D82499C7C8DB4E739FCEBE0E8F2FFAA0F40549675.
Map session 2026-10-06 23:56:42.346--23:57:44.170: 982,868 completed
Native calls, 21,456 paired commands, 57 rebuilds/captures. Full Bridge and
file delivery are verified, including session-delivered and two completed inputs.
154 rejected shadow requests and three explicitly cancelled definitions mean
calculation coverage is incomplete despite successful delivery. The analyzer now
separates delivered results, selected calculations and exhaustive shadow coverage.
Player8 has 25 observed entry/exit units, 100 movement observations and 32 distinct
movement command identities; observations and unique commands are not conflated.

Retained original schema1 inputs in bridge-inputs-20261006-235642:
- bridge-1-174.bin: 4,619,815 bytes; SHA256
  C1765553075387D23183D792726DAC98BF1DEA8E6B444C908EE6C8325C0283FC.
  Keep op670225/parent670149, raw native components101/1, CF mode0,
  native order target1 -> attacker101, native boolean1.
- bridge-1-204.bin: 4,619,839 bytes; SHA256
  3E5D974B7684C5F00490E2DE1D0BCBC388BB50A37EFEA7EACD798BF1A83C6121.
  Group op828296, planning root828295, stored decision12, phase6,
  tribe4364/global2416650. Its mode remains a hypothesis. The original process
  links this root/decision with 30 stored-route observations, 26 distinct commands,
  23 units and six groups, not 30 new commands.

Audit renewed: all122 decision functions, all32 full Absolute contracts, all42
physical/virtual topology functions against installed Native SHA256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
No new Native entry/ABI/backend/owner is introduced. E2610 directly tests A/B
before considering C, including symmetric A/B branches in each applicable pass.
Eligibility/mode gates are unchanged: mode0 excludes class1; mode1 first excludes
class1, then permits it. Raw native access permits native-team ownership or nonzero
building capturer. The geometric adapter additionally retains the Gate-mod rule
that owner or capturer must be allied to the actual requesting player. Immutable
Gate direction filters remain distinct from raw native component control. The
89/90 and534/540 permission warning is still not full unit permission coverage.
Fixes1.24/SE2.13 topology changes are already included in the installed input;
no shared owner, Extender source, public interface or executable patch is changed.

The old adapter incorrectly made known A/B endpoints unknown whenever C>0.
Now EndpointsKnown independently validates A/B tiles, matching PCLs and subject
Global IDs. ThirdEndpointUnknown records unresolved C without discarding these
edges. Known routes can prove Reachable; unresolved transitions still prevent
NoRoute. No arbitrary component anchor is used for C. In the retained keep input,
records8/9 (buildings466/472, owner8) connect101/1 with correct endpoint PCLs;
their C100 remains physically unresolved. Gate adjacency is not accepted as a
confirmed bridge-parent assignment.

Production Prepare/Pump replay of BOTH ORIGINAL inputs now yields:
             uncut           only703         all-hostile
forward      Reachable       Unknown         Unknown
reverse      Reachable       Unknown         Unknown
The same results hold in the alternate-mode replay, explicitly marked hypothesis
instead of reusing the observed mode0 CF result as a mode1 observation. Original
keep replay matches both raw macro boolean and native-direction uncut geometry.
This is conditional parity, not permission for a behavioral policy. Effective
policy stays Unknown for every result. Missing actual C endpoints and uncertain
bridge-parent/boundary authorization still block a negative cut interpretation.
The next evidence task is to trace physical C-endpoint production against the
native connection layout using these offline inputs, not request another broad
raised/lowered game comparison or invent anchors.

Cost/coverage changes: ordinary group hypotheses are counted, but group Pre
inputs for every player are retained in a bounded group index and scheduled in both modes only
after stored deck-route evidence. Keep checks and selected-target comparisons
remain scheduled; keep and proven groups are prioritized. Unresolved bindings,
retention evictions, queue rejections and cancelled definitions are explicit.
Historical Pre input/clock and planning/decision context survive promotion. Exact
query definitions are reused with separate current observation references.

All consumed copied grids, special predicates, connection fields, identities,
roles, alliances and deck contracts are compared before sharing a content token.
Tokens contain no map arrays; result keys cannot keep all historical snapshots
alive. At most eight prepared content/player/Gate-publication entries are held.
Prepared maps/connections/decks are shared by both directions and modes; the
permanent shadow runtime serially reuses one private traversal workspace. Cut/
visited state is cleared before reuse. Where no known class1 transition exists,
the second traversal has identical known adjacency and is omitted; uncertainty
still produces Unknown. Class1 second-pass and structure-required semantics remain.

Capture, content comparison, live input validation, preparation, search and result
formatting costs are reported separately. Capture includes content comparison;
compute includes preparation/search/result formatting; formatting scope is result
and control records, so the totals must not be added as independent measurements.
Writer costs remain separate. Existing64-record/2ms and64-KiB/2ms output bounds and
post-map delivery markers are unchanged. Offline quiet-load prefix allowances
are not a measured live-volume claim. Real changed planning/command bursts may
still exceed1MB/min; no general new game run is required for this offline step.

Regression entry: bridge-uncut-regression.py; report bridge-uncut-results.json and
four production replay transcripts retain hashes, directions/modes and outcomes.
Runtime preflight covers all19 compiled sources, installed public members, JSON,
MonoBehaviour callbacks, permanently rooted publishers/hooks, workspace mutation
checks, XAML and CRLF. No new game field is used. Version and README unchanged.

Build/installation 2026-10-07 00:35:12: the prescribed elevated build.bat ran once successfully with zero warnings/errors. Bridge assertions:38041; Gate assertions:3840; eight frozen regressions passed. Installed/local DLL SHA256: 99E58D4687EA4F146380E8A3043686D6A799ADD77995BEF238FA54A858359E61. Transcript: bridge-uncut-build.log. Latest quiet production fixture:982868 calls,21456 command pairs,57 rebuilds,41255 bytes with prefix allowance over61.824s. Original artifact full comparisons took78.478/74.643ms offline; these are not live frame measurements. Uncut baseline parity is established; cut variants remain Unknown and behavior remains inactive. No further game start is requested for this step.

## 2026-10-07: exact third endpoints and native coupling correction

Installed Native SHA256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
The existing full 122-function decision audit, 42-function physical topology audit
and 32 Absolute hook contracts were renewed before runtime edits. Eighteen complete
additional/overlapping bodies, class dispatch bytes and data references are retained
in bridge-third-endpoint-evidence.txt. Database omissions are explicit: D7D50,
D7E90, D8040, D81F0 and D83B0 have complete installed bodies but no function rows.
They are not new hooks or inferred signatures.

F4540 dispatches by connection class through table3125D0; class3 -> D7E90,
class4 -> D8040. Their endpoint geometry uses gate origin/size, orientation0
(south entry/north exit) or2 (east entry/west exit). Large size7 uses midpoint3
and separation8; small size5 uses midpoint2 and separation6. Both read C from
PCL(originX+1,originY+1). The pure adapter reconstructs this coordinate from
A/B positions only when the exact signed geometry, packed lookup, C and subject
Global-ID all agree. Unconfirmed classes retain verified A/B and unresolved C.
All11 small gates in each original input have matching C, including own gates
466/472; no arbitrary PCL anchor and no additional native search are used.

The production adapter, not only an independent probe, replays both original
inputs in both directions and both modes: noCut Reachable, only703 NoRoute,
allHostile NoRoute, cuts0/15/45, unknownRecords0. Original artifact hashes are
unchanged. Keep mode0 also matches raw native control and native-direction
geometry. Group modes remain hypotheses. Every effective policy stays Unknown;
this proves the copied-graph separation, not full raised-map/unit authorization.

Correction to earlier parent claims: gate updaters write connection record index
to native building manager+GameID*32C+32E, corresponding to public field2D2
r_GatehouseId. This is not an audited bridge-parent Building-ID. The old Bridge
index, deferred snapshot and shadow authorization incorrectly interpreted it as
one. All three consumers now use confirmed spatial coupling. Raw field values
remain opaque, including the retained schema1 slot name NativeParent.

Coupling source-links BugfixesAndQoL/SynchronizedGatehouseReachabilityPolicy.cs
into the Bridge runtime/tests: B9330's ordered perimeter, exclusion of previously
selected ID, first two distinct eligible live bridges. Native eligible alive=2;
NeedsInit is not silently accepted for this lookup. No owner filter is added to
coupling. Multiple gate sources produce an explicit ambiguous association. Parent
identity/owner/capturer are separate from bridge ownership and permission. Negative
policy authorization remains conservative, including differing parent/bridge owners.
Copied parent identity/roles participate in exact-content cache equality and live
validation. Optional schema1 coupledParents5 records those facts for new captures;
old original captures remain valid and do not acquire invented parent evidence.

Workspace review: BugfixesAndQoL ReachableEnemyGatehouseRuntime already uses this
native perimeter lookup for up to2 synchronized drawbridges and tests exterior
approaches. It does not prove enemy lateral deck exclusion. AIPreplacedBuildingFix
only stores r_GatehouseId in a diagnostic snapshot; the property is not consumed
as a lookup. EnemyGatePathfindingTest logs/fingerprints the value as explicitly
opaque. CastlePlanner BlueprintLayout.TryFindAdjacentGate matches AIV footprint
axis, centered five-tile shared edge and frame/build order for blueprint/render
orientation. It is not a runtime identity or reachability provider. ExtraFeatures
and APIShared gate automation follow C5300 recipient lookup and do not interpret
r_GatehouseId as a bridge parent. No change to those mods is required by this finding.

Runtime preflight: actual public SHCDESE fields XBegin238,
YBegin240 and grid248; public tile API GetTileBuildingId(int)->ushort,
GetTileId(int,int)->int, IsTileInsideMapBounds(int,int)->bool and
IsValidTileId(int)->bool verified against installed assembly. No publicized-only
member was added. Static publishers/rooted native callbacks survive startup
cleanup; JSON/lifecycle/published-hook mutation and CRLF checks pass.

Remaining gates before behavior activation: full raised-boundary equivalence for
all supported orientations/height/special cases, authoritative Gate permission
coverage and synchronous bounded decision-time answers. Queue/offline completion
must not change an already issued command retroactively. Existing89/90,534/540
coverage warning remains an explicit limitation. No physical flags/PCL/path writes,
API additions, new hooks, version or README edits.


## Offline acceptance and installation (2026-10-07)

Production replay of both immutable original artifacts passed in both directions and modes: Reachable uncut, NoRoute after cutting only703 and after all hostile decks. Eleven gate C endpoints per original input match the reconstructed native field. Original hashes are unchanged. Bridge tests passed 38082 assertions; all eight frozen log/control regression scripts passed. APIShared baseline/preset/consumer tests and BugfixesAndQoL policy/native/queue/movement regressions passed through their prescribed drivers. Installed DLLs match workspace package hashes in bridge-coupling-installed-hashes.json. APIShared and Bridge runtime builds had no warnings/errors; BugfixesAndQoL retained the known Mono.Cecil version warning only. Runtime/JSON/lifecycle/public member/permanent hook/XAML/CRLF gates passed. No game was started. Version, README and the Script Extender fork were not changed.

This establishes conditional copied-graph reachability, not full permission or early planning equivalence. Effective policy remains Unknown and behavior unchanged. Early seed/distance output, complete effective Gate permissions and physical raised-state equivalence remain activation prerequisites described in BRIDGE_FIX_INTEGRATION.md. Quiet synthetic load produced 41255 bytes including prefix allowance for 982868 calls and21456 commands; this is not a live volume or frame-cost measurement.

## Offline native reference proof (2026-10-07)

Full current hash unchanged. Complete installed planning/raise/helper bodies are
retained in workspace `_inspect/BridgePlanningTests/native-evidence.txt`, with
full-body hashes in native-contracts.tsv.69 copied planning comparisons and144
actual raise/direction/rebuild fixtures pass; see that folder's RESULTS.md.
D95E0 R8 selects2000/6000 queue cap; R9 is unused. Building blocking byte is
independent of class. D9190 cardinal expansion mask100031 does NOT reject raised
flag40000000; a generic deck-blocking planning flood does not reproduce Vanilla.
107160 special start(kind>=5 except15) can give a component even with40001000.
Use full special inputs, not a flags-only empty-component assumption.

Installed SE2.13.0.0 hash7F7750481B392007CCCAD6D609554FBA138D8ED2781AAC54CCE0B235FC5F39F4
still has enum/storage count89 and erroneous per-class stride89; native stride90
is confirmed by full181E00 body. A dormant copied90/540 adapter is tested;
slot89 coverage does not extend valid game enum values. Native E2610 accepts any
nonzero capturer; effective Gate rules are more restrictive and remain authoritative.
These are private synthetic proofs, not newly observed runtime decisions. No
behavior patch is activated. Old artifacts lack mutable early planning inputs.

## Copied topology and decision-time preparation (2026-10-07)

Current full native hash: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
The private reference manifest now retains 30 complete bodies (including 2D250,
2C5A0 and CF360), plus the two previously audited table readers. The unchanged
122-function decision audit and 42-function topology audit remain the provenance.

VirtualTopologyRebuild is a resumable E49D0 flood over copied, temporarily gate-
closed inputs. It preserves scan order, native packed row ends, cardinal/diagonal
transition order, special107160 seed admission, 999-component limit, full counts
and total. Missing special input, invalid transitions and the component limit
prevent a negative proof. VirtualRaisedPlanning publishes flags, edges, labels
and counts together only after a proven completion; macro endpoints are concrete
fields and therefore read labels from that same grid, including verified C fields.
VirtualPlanningBuildings reconstructs C4BF0's live types45..47 and D8CE0's forced
state2 aperture closure from copied native records, retaining separate type and
blocking-byte inputs. No physical grid or original path is modified.

VirtualPlanningCaller reproduces 2D250 target/bank resolution and threshold90/120
(radius50/70/98), cleared seeds, CF360 seed cap and D9190 parameters. 2C5A0's five
outputs are separately compared. The private Fixes-equivalent 2C5E1 replacement
uses an explicit current count table and preserves its continuation. A separate
installed NativeX64-backend test validates Bridge's entry on a copied body with
that interior jump. This preserves Fixes1.25.0's interior ownership; no competing
hook is installed. Synthetic effective counts are not historical Fixes values.

101 planning cases, 144 native anhebefunction cases, special seeds, alternating
400/402 packed rows and the 999-component boundary compare productive kernels
against native private-memory execution. Whole grids/count arrays are checked.
The passive collector and schema2 adapter replay captured native seed and distance
output. Original calls are performed once outside the observer; capture failures,
nesting, identity changes and map end are isolated and explicitly marked.

The first eligible fresh player8 2D250 family is copied before/after its D95E0 and
D9190 children. It records real players/arguments, future and selected bank, seeds,
visits, queues, controls, candidates, directions, row records, coarse records,
building records/IDs, castle scalars and current hash-bound90/540 tables. Stable
roles/building identities and physical inputs are checked again before sealing.
Exact byte repeats reference prior definitions. The schema2 planning artifact
contains the historical keep input; a matching bridge group references its native
military ancestor, never a merely chronological planning association. At most two
artifacts/session, one64KiB block/render,64 records/render and target2ms are retained.
No permanent callback or new hook/public API is added; Trace and its render publisher
root the collector across startup cleanup and bounded post-map delivery.

Schema1 remains readable; missing historical planning arrays are Unknown. Both
original artifacts retain their hashes and uncut Reachable/single703 NoRoute/all-
hostile NoRoute results in both directions/modes. The complete decision-time arrays
were absent from those original captures, so historical candidate reproduction
is still not claimed. First-family copy cost is measured offline, not a gameplay
performance guarantee; unchanged background callbacks make no additional full
copies. The behavior fix remains disabled, APIShared0.4.10 and Bridge0.1.0 unchanged.
The final group association also accepts the exact retained DecisionState.Root
when a later Phase6 frame differs from the original planning ancestor. Both frame
IDs are preserved; an unrelated retained decision cannot claim the bundle. Two
additional source-root regressions pass. Live capture requires a matching military
parent/player before making any full copy; its absence is separately marked.
The corrected prescribed build passed and installed the verified package.

## Schema2 disk replay and real-capture readiness (2026-10-07)

The productive binary importer validates magic/schema, exact section extents,
payload length/SHA256, unique definitions, references, installed provenance,
source session, actual distance bank and target-selection frame identities.
Schema1 remains readable; it supplies no invented planning state. Both frozen
original artifact hashes remain unchanged. Truncated, partial, modified and
validly hashed but wrongly associated selection artifacts are rejected.

A written synthetic Schema2 fixture now feeds the productive importer, copied
geometry adapter, native temporary-closure oracle and planning kernels. Entire
seed/weight, distance, visit and queue arrays, control blocks and candidate order
match the recorded native outputs. Missing or differing unmodelled controls block
baseline proof. This is synthetic evidence, not a historical real-plan replay.

C4BF0(1) disables the specific connection ID of each live class45..47 gate;
restoration is distinct. The collector copies native alliance IDs, connection IDs
and per-stage macro records. Native E2610 eligibility retains its any-nonzero
capturer semantics; this is explicitly separate from effective Gate authorization.
Unknown endpoints or native local-capacity excess leave the oracle unknown.
Six native gate orientation/state fixtures check temporary and restored results.

The existing 2C5A0 observer records its actual attacker/target, selected tile,
target castle tile, five post outputs and the separately read native tile count.
No earlier global value is attributed to this invocation. The bundle is sealed
for publication after its original military root finishes; target frames cannot
mutate an already queued artifact. At most two capture attempts and one complete
planning plus one group artifact are allowed per session. A failed artifact
association permits the second attempt. A readiness marker names prerequisites.

Already observed bridge groups are retained until bundle selection. Group
artifacts freeze their definition, session and current/retained source root before
lazy output, so map changes cannot rewrite those references. A regression covers
a later military frame linked through its exact retained decision root and output
after map change. Publisher limits remain 64 records or one64KiB block/render,
with the existing target2ms budget and delivery markers.

The behavior fix remains disabled. APIShared0.4.10, Bridge0.1.0, all public APIs,
32 hook owners, Script Extender fork and README files remain unchanged. One real
player8 bundle is still required: permanently lowered bridge, closed gatehouse,
Gate/Fixes/manual bridge feature active, no own moat work. Keep the process open
after map end until session-delivered and both artifact completion messages.
No further general raised comparison is requested. Real uncut replay must match
before only703/all-ineligible virtual variants can authorize the decision fix.
Latest prescribed elevated build: PASS, zero warnings/errors; package equals installed DLL.
Bridge SHA256: FF2C12906037A5A9EF9BF9FE5944C3578ADBE4538249C615EBAA2354B7512306.
Checks:9516 private Native assertions,101 planning cases,144 raised cases,38088 Bridge
assertions,3840 Gate assertions and eight frozen regressions. APIShared0.4.10 hash
unchanged. Native fixture copy40.760ms is offline-only; actual gameplay costs remain
to be measured. The full1000-slot candidate table now preserves/checks both columns.
Offline tool: EnemyBridgePathTest.PolicyTests.exe --planning-replay <planning.bin>;
--planning-group-check <planning.bin> <group.bin> checks exact source identity only.
No game started; no behavior fix enabled.

## 2026-10-07: Dirty decision capture is independent of shadow publication

Frozen process:07.10.14:11:53-14:13:14. Whole appended log SHA256
D1472AF541E187C9ECDA96AAC9228ECDDB79426A1FD463FCBE7CBF60279992AC;
byte-exact final process SHA256
6CDB31CAAE0C7BF454ED2B25F7C1455E4FCE75E86DABD7EC031808ADDE660F51.
1,673,891 completed native calls;34,009 paired commands;97 coherent rebuild
captures;119 completed shadow queries;100 rejected and21 cancelled. Delivery
is complete, selected computation coverage is not. Four player8 plans saw Dirty1
and were previously skipped by our own collector. Native2D250 does not rebuild
or reject its cached component inputs merely because Dirty1 is set.

The collector now owns a session/map identity independently of the invalidatable
shadow publication. It copies the actual decision-time native fields even Dirty1,
records Dirty/native revision/copy time, validates identity, thread, bank, tables,
physical arrays and buildings, and rejects real input/revision/Dirty transitions.
Capture completeness, pending topology and negative-policy eligibility are
separate: negative policy is always disabled. No cached shadow fields replace
missing actual inputs. The existing copy owner supplies a separate immutable
physical/role/connection input for this bundle, without publishing it as coherent
negative topology or changing live fields. Original calls and32 hooks are unchanged.

The selected real target is the first suitable fresh player8 entry phase4.
Phases0/2/3 are preparation and do not consume the maximum two attempts.
This is essential in the frozen process: only root667836 consumes phase4->6;
the earlier three roots consume0->2,2->3,3->4 and must not occupy the only
planning artifact. Observed native/effective keep responses and actual consumed
military state are stored alongside the existing target selection records.
Target recording errors reject the bundle and permit the second eligible attempt.

Planning publication uses its own copied inputs, not keep-access's potentially
missing shadow input. Later groups still require the exact current or retained
decision origin. If command-Pre shadow data were absent, the first matching
bridge group takes a fresh copy at stored-path observation; metadata explicitly
says this is later evidence, never fabricated command-Pre data. Retained actual
XY arguments are mapped against that own copy; no old plan snapshot supplies
group physics or roles. Dirty group copies are artifact evidence only and do not
run six expensive virtual variants. Critical keep requests precede group work.

Command transport uses exact numeric envelopes and reusable frozen payload
and context definitions; searches preserve nullable native/signed effective
results, full64 call counts, event and native parent IDs in bounded numeric rows.
The analyzer reconstructs both, rejects missing definitions and broken rows.
Both command and search partial batches flush before map-end delivery. Existing
64-record/target2ms render and one64KiB artifact block limits remain unchanged.
Input-copy, coherent-copy, compute, format and output costs are separately named.

Offline verification:103 native planning cases,144 native raised cases,
10,068 private-image assertions; productive capture/write/import/replay passes
Dirty0 and Dirty1 with full fields, controls and both candidate columns. Map,
revision and Dirty changes, discarded shadow publication, nested frames,
exceptions, two attempts, missing target data and bounded post-map delivery are
covered.38,092 Bridge assertions pass, including own Dirty1 artifact publication
without a coherent shadow snapshot,100 rejections and21 explicit cancellations.
Nine frozen log regressions pass. Unchanged workload fixtures remain below1MB
including prefix allowances. The latest command-transport-only replay changes
7,128,970 to6,695,933 bytes; this is only6.1percent and excludes the new search
serialization saving. It does not establish the full real-run volume target or
in-game timing. Large active bursts and computation cost remain measured limits.

APIShared0.4.10, versions, README, public APIs and Script Extender fork are
unchanged. Behavior remains Vanilla. After the prescribed build, one focused
real run is required: bridge permanently lowered, coupled gate closed, Gate/Fixes
and manual bridge feature active, no own moat work. Keep the process open after
map end until session-delivered and both artifact completion messages. Replay
uncut real planning first; only then assess only703/all-hostile variants, with
pending topology explicitly accounted for. No general raised counterrun needed.

Prescribed elevated build07.10.2026 14:43:52:PASS; installed/package SHA256 DF3C2C0F32B791A43E1E19EB6042D3233DA5EDE5A696B1AFB492B35D94AADA7E.
Runtime:0 errors,1 CS0649 warning in shared TemporaryCountsOnly (not modified here).
APIShared0.4.10 SHA256 unchanged; no game was started.

## 2026-10-07: real continuous planning and conditional raised replay

Frozen regression: `_inspect/EnemyGateBuildingContextAudit/real-plan-20261007-151016`.
The full archived Log_264 SHA256 is 598639F9EB2DBB7FEB7D9705AE2CFA392BE447556A1E277404B3623F5991D3CB.
Planning SHA256 48EB96C1902815BC062B4C87777679A49FFCF6B38997AEA3F72FE5BCA373A552;
linked group SHA256 6E0437D565FCD4CA77D4F1CD1A56DA04F465EE3103D46FD3958893390C0BB461.
Later LogOutput processes are excluded. Original binary/log files are byte-exact;
manifest and productive replay reports retain full hashes and source paths.

Full installed native audit remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2:
122 decision/path bodies,42 topology bodies,30 private reference bodies plus2
native table readers. Installed members/backend, runtime JSON/lifecycle and
permanent publisher/hook checks passed. Runtime work remains rooted by static
Application.onBeforeRender and permanent native/event owners after startup cleanup.
No new hook, public API, game-member access, JSON dependency or executable mutation.

The productive baseline now starts at caller-pre, validates CF360-derived R8,
its mode0 scratch controls C0/C4 and target-bank selection, clears seed state as
2D250 does, then carries its calculated Seed output through Distance and caller
completion. It never reloads recorded seed-post/distance-pre as working state.
Full field/queue/visit/controls/candidate-column comparisons remain. Tests separate
shared immutable section references before corruption checks, so mutating one
input cannot accidentally mutate its expected Post evidence too. Private capture
fixtures were corrected to put 2D250's bank write BEFORE D95E0, matching native order.

Real uncut replay matches the observed fields and 2C5A0 projection. Native count0
is kept separate from effective Fixes count132415. The copied PCL histogram and
zero-cut rebuilt count both confirm132415. The canonical Fixes1.25.0 owner at
2C5E1 reads its extended table; it is not replaced. Supported virtual labels remain
bounded to999; unsupported extended labels return unknown rather than being guessed.

Topology states are now explicit: captured physical directions; physical raised
overlay; E49D0's C4BF0(1) closure for the global flood; restored physical publication;
then an independent temporary closure for planning. The captured physical map
supplies special107160 data. Active macro-subject globals and coupling identities
are validated; A/B use native offsets36/48 and are mapped through concrete tiles.
Unknown C preserves independently known A/B witnesses, but cannot prove a negative.
Coupling comes from APIShared; bridge/gate owner, allied owner, capturer and allied
capturer permission remain separate. No native/default permission table is invented.
Native D9190 permission semantics are explicitly not effective Gate unit permission.

Controls on the same historical inputs:
- Original: CF Reachable, seedShortLimit=True, origin103/target1, seed/distance changes0/0.
- Global rebuild WITHOUT deck cut: CF Reachable; seed/distance changes0/0 and count132415.
  However one tile is added and one removed. The first removed tile123127 (326,350)
  has flags0000B000, old/new PCL1/0. No split or merge is observed. Therefore Dirty1
  is not silently promoted to a current, complete negative topology publication.
- Only703 (15 fields): CF NoRoute, R8 True->False, origin105/target31;
  4000 changed seed fields,34878 changed distance fields; observed-target count116982.
- All unallowed confirmed coupled bridges (45 fields): same first R8 change and
  same field-change counts; origin107/target31, observed-target count116964.

These are conditional calculations on captured physics, NOT live policy results.
Revision43, Dirty1, planning clock788991761, physical capture789011290 and query
observation789073802 are retained. Group input independently retains native
revision46/Dirty0 and its actual capture timing. Legacy artifacts missing validity
metadata remain readable but their cut assessment is explicitly blocked.

Important integration limit: this real 2D250 uses mode0/candidateDistance0. D9190
preserves the434 prior candidate entries, including both table columns. 2C5A0
projects the stored selection225464; it does not select a new target. Therefore
reports do NOT call the unchanged candidate table a fresh candidate choice or
invent a new virtual target/phase. First changed planning parameter is proven;
a fully replayed subsequent target consumer and pending update semantics remain
release gates. A future decision patch must use the same valid virtual publication
for early fields, castle checks and late formation/equal-PCL decisions. Unknown
preserves Vanilla; successful alternatives stay allowed. No late movement block.

Runtime diagnosis: changing command values are fixed31-column numeric records;
only constant kind/id/global/type identities are defined. Identity comparisons are
numeric before formatting. Original envelopes, parent/event/context, full64 returns,
retained arguments/a6, positions/PCL, search counters, promotion and timing survive.
Duplicated Post aggregate details point to the command envelope and matching Pre.
The reader handles both old12-column frozen traces and new31-column transport;
missing identities/torn rows are rejected. Full-row delivery remains64/target2ms.

Fresh or changed strategic keep decisions are prioritized. Unchanged keeps and
selected-target hypotheses are counted separately without duplicate six-variant
searches. In production, full group comparisons focus on the retained planning
artifact's exact decision root. Other group calculations are marked skipped,
without dropping their route/command evidence. Queue rejection, cancellation,
intentional skips, completed calculation and file delivery remain separate facts.
Groups/alternative modes remain hypotheses; native castle direction stays target
->attacker. Historical immutable inputs are never replaced by a newer observation.
Artifact output stays one64KiB block/render; session-delivered remains unchanged.

Frozen population:1837071 native completions,36747 command pairs,105 topology
copies,239 rejected computations and10 cancellations. Full capture/delivery is not
full calculation coverage. Command-only transport replay reduces Bridge bytes
including prefixes7894389->6453084 (18.3percent):6420 detailed observations through
352 identity definitions. This is OFFLINE serialization, not an in-game timing or
under1MB/min acceptance. Existing unchanged-population volume fixtures pass;
active burst volume and game compute cost remain open measurements.

Behavior fix remains disabled. APIShared stays0.4.10; all versions, README and
Script-Extender fork remain unchanged. No new game start was performed or requested.

## 2026-10-07: bounded consumer acquisition and historical flood reference

The completed Log264 plan lacks the inputs of2C480's downstream consumers.
No new virtual target or full phase replay is claimed. Historical replay explicitly
returns Unknown for missing consumer inputs; captured434 D9190 mode0 candidates
remain inherited. Recorded Post fields are never substituted for full computation.

The private reference now retains41 hash-checked complete bodies (including3C2E0,
2C480,10DF60 and115B10), plus2 readers. Unsupported outbound branches trap; full
3C2E0/2C480 execution is NOT validated merely by including their bodies. Executed
native comparisons validate1126B0's one-based unit target selection and all five
availability consumers:112370/1123E0/112200/112450/112190, signed5999 boundary and
both reservation modes. Productive byte-copy kernels agree on complete buffers.

A hash-bound replay of the original real plan supplies the separately validated
native temporary gate-closure input to E49D0's full component flood. In this narrow
reference the building update list is empty; it does NOT claim replay of live
C5040 building updates. Entire320800 component grid,1000 field-count entries,
component ceiling and total agree with the productive flood. Changes versus the
old Dirty1 publication are exactly:
- tile123127,326/350,flags0000B000,edges0: oldPCL1 ->0.
- tile290885,414/627,flags00008000,edges249: oldPCL0 ->1.
The former cannot seed the ordinary flood and has no incoming flood inclusion;
the latter is included by the copied directions. These differences show disagreement between captured labels and the copied
physical rebuild; they do not authorize a negative live decision. Dirty/revision and
old versus rebuilt labels stay distinct. Policy remains Unknown.

Acquisition uses existing3C2E0,2C480,10DF60 and115B10 observers, no new hooks.
Only the selected player's own phase4 military entry and planning-root consumer
are captured. Boundaries carry session,root,op,parent,actual players,clock,Dirty and
native revision. Capture2C480 Pre/Post and builder/weight Pre/Post; retain own
military exit. Required child stages are checked before artifact publication.

Concrete new inputs at2C480 entry, not replaceable from Log264:
- unit occupancy4C559B0 (320800 ushort),height4DDD350/base-height4E2B870 and
  terrain owner4E79D90 (320800 bytes each),selection mask53AD4B0 and seed field;
- unit manager67E8400: bounded next-ID1..10000,header65C and490-byte records,
  including reserved storage without public ID0 lookups;
- tribe manager7CC6720:2A-byte prefix and4500 raw688-byte slots;
- candidate working span2E76F10..2F91E24,derived from the last eight-player
  candidate table extent (11AF14 bytes),and nine player records starting379AE00;
- actual10DF60 cost branch byte8574B90; current consumer flags/components/edges,
  building-ID grid and bounded live building records.
All are copied immutable byte storage; no large interop structs constructed.
Unchanged definitions reuse exact own bytes. Additive consumer capture version1
uses the existing schema2 artifact; old schemas1/2 remain readable with unknown
consumer coverage. Import checks complete stages,frame association and capacities.
Local unit/availability handoff replay is labelled partial: it is not a computed
candidate-builder/weight or full military counterfactual.

Limits remain two capture attempts,one planning/one linked group artifact,64 log
records and one64KiB artifact block per render with target2ms. Existing tests with
dummy native pointers do not dereference them; actual capture is tested on the
private native image,including file write/import and mismatched-frame rejection.
APIShared0.4.10,versions,README,public APIs,SE fork and permanent32 owners unchanged.

Next acquisition: same prepared save,bridge permanently DOWN and gate CLOSED,
Gate/Fixes/manual bridge feature active,no own ongoing moat work. Capture first
fresh player8 phase4 planning and linked bridge-relevant group. Wait after map end
for session-delivered and both complete artifact/hash markers. Look for
planning-consumer-captured and planning-consumer-coverage with hasConsumer=True
and hasMilitaryEntry=True. No raised counterrun requested. Fix remains disabled.


Final review/build 2026-10-07: the second review added explicit consumer building
count/record and Post player-buffer extent checks. Native capture/write/import
fixtures Dirty0/1 pass including child-frame corruption rejection. Full historical
consumer replay remains Unknown; a successful local handoff is not full-chain proof.
Final prescribed elevated build.bat /nopause completed once, after preflight and
review:110 native differential cases/10095 checks,144 raising cases,38104 Bridge
assertions; existing Gate regression9894 assertions and frozen-log regressions pass.
Only existing Shared CS0649 warning; zero build errors. Package and installed DLL
SHA256 both68CE104F5FCBBCC833B158B3A4C766525034324AE22C39E8674550311856570C.
Installed APIShared0.4.10 unchanged. Behavior fix disabled. No version,README,
public API,SE fork or competing hook changes. Runtime/game cost of the new bounded
consumer acquisition still requires the targeted run; synthetic copy timings are
not game-cost measurements. Build report:consumer-final-build-20261007.log.


Offline consumer closure review 2026-10-07 (17:15:58 real session)

Frozen inputs: real-consumer-20261007-171558/Log_267.log SHA256
71120296E01A098ED7BF45E8DE94A4D36D4C8DADC84238E79FF0051FF782BE2C;
planning.bin 3C5290A9081930B4E0B3D55A537217DA2CDD04A497034403585D29ED059DB7AB;
group.bin CDBB2B69FAEA1895A0FA963597A051D64E6D02ADB4F13E78301F4F142CB607D7.
Process section and sources retained in SHA256.json. No original bytes changed.

Full feature evidence now retains 58 hash-validated private reference bodies and
two readers, plus the existing decision/topology audits. Retaining a body is not
proof that its whole historical call chain has executed. The new productive
115B10 weight kernel and 193C80/193D90 helpers match all output bytes against the
private native reference for both 70 and150 limits. Eight synthetic weight cases
cover signed-distance/score boundaries, inactive targets and unit blockers.
Both real-input weight branches also match native:70 reproduces recorded output;
150 differs by100 bytes. Actual inputs3665F10/3665F28 were not recorded. Matching
Post values does not establish those inputs for a counterfactual.

The full2C480 builder/CF020/military3C2E0 consumer remains Unknown. The fullC5040
Dirty rebuild also remains Unknown:67E6424 building dirty/counter controls and
all3999 native updater slots are missing. Existing empty-updater flood comparisons
do not explain132473->132471 or authorize a negative Dirty decision.

Consumer capture version2 adds the exact opaque mode values at weight Pre/Post,
full updater slots/controls, packed coordinate validity, effective combat and
building-class tables, and consumer Pre/Post work controls/queues/coordinates/
visits/distances/targets. These are passive own-frame copies via the existing
hash/range-checked reader. No hooks, game writes or additional searches added.
Importer validates extents, stable mode inputs and frame/identity association.
Old schema1/2 and consumer-version1 artifacts remain readable; absent inputs are
explicitly Unknown. inputs-present is not full replay or fix authorization.

Private producer/write/import/replay cases pass Dirty0/1, including corrupt mode
and wrong-frame rejection. Native suite:118 differential cases/10229 checks,
144 raising cases. Bridge suite:38109 assertions, including3776002-call/66689-
command population and bounded quiet output. Costs measured offline, not in-game.

Constant stored-route contract fields now have one route-format definition per
session. Numeric observations, paths, bindings and full decision chains remain.
Frozen transport model preserves reconstruction, movement counts, definitions
and chains; saves470140 bytes from11282251, yielding10812111. This changing-run
model is not the under1MB/min quiet-operation proof or an in-game measurement.

Installed SE2.13.1/native/backend contracts remain valid. Canonical Fixes1.25.1
preserves2C5E1 counter hook;10F150 removes discarded-EAX push/pop, so later planning
must retain the effective owner distinction. Permissions remain separate from
spatial APIShared coupling; negative policy and behavior fix remain disabled.
No version, README or Script Extender fork changes by this work.

A parallel migration added APIShared.UnitAccess calls in Bridge source. Its source
is included in offline policy tests; installed APIShared currently lacks it.
User chose the other chat to finish and install APIShared first. No Bridge runtime
build/install may proceed until that dependency is available and validated.

Next necessary acquisition after verified Bridge installation: same save, bridge
permanently DOWN, gate CLOSED, Gate/Fixes/manual bridge feature active, no own
ongoing moat work. First fresh player8 phase4 planning and exact linked group;
wait after map end for session-delivered and both complete artifact/hash markers.
One bounded planning plus one group artifact, maximum two attempts. No raised
counterrun. Full candidate/Dirty replay and fix approval follow those actual inputs.

Final independent checks: all11 existing frozen-regression scripts pass, plus
new real-consumer hashes/closure/transport checks and producer v2 artifact tests.
Runtime verify.ps1 passes JSON/lifecycle/publisher/permanent-hook/real-member/CRLF
checks after preserving the parallel UnitAccess migration. Source inclusion in the
offline project is required because it does not reference the runtime APIShared.

The existing Gate test executable was also attempted from its own project folder:
its native RedBird capturer cases pass, but NormalCursorPreviewContractIsExact
fails at the reference-first/filtered-last DB650 source assertion. Gate source is
being changed in parallel; no Gate files were modified to hide this failure.
This run must not be reported as a successful current Gate regression.

No runtime build or installation executed in this work session. The prescribed
Bridge driver remains pending the user-selected APIShared installation by the
other chat; final installed signature/hash and current owner checks must run
before that build. Do not request the acquisition run until installation succeeds.


Hook ownership integration 2026-10-08

The current APIShared topology owner atE49D0 remains permanent. Its production
ExecuteProbePclRebuild callback publishes optional synchronous observations through
IEnemyBridgeTopologyObserver in EnemyBridgeDiagnosticBridge. Normal calls execute
original exactly once; manual-probe repairs return effective0 without an original
call. Null native result and originalCalled distinguish suppression/original failure.
Publisher availability is set only after transaction and all three repair guards
have validated; observer exceptions are counted and isolated. No fallback detour.

Bridge keeps32 logical diagnostic sites but owns30 executable entry hooks. E49D0
and111C00 are excluded in BOTH live entry validation and preparation. Topology ABI
is int. Existing site indices and historical formats remain valid. Own hook readiness,
shared topology availability and effective-only ladder coverage are separate.

Fixes1.26.0 SmarterSiegeLaddermen owns111C00 (objective ranking) and attachment
ranking inside its downstream routine. The replacement returns-1 for native fallback,
0 for no objective or an approach tile, writing target coordinates/task and reserving
the objective. Bridge never observes or claims that selector's internal return.
It takes its own siege candidate table Pre/Post at122B40 for commands3F3/3F4 and
links effective reservation changes to same-consumer movement events and validated
current Unit/Global/owner/task/state. Missing movement, multiple reservations or
commands, replaced tasks, ID/role reuse remain unresolved. No extra native search.

Installed Extender2.14.0 exposes publicUInt16 r_ControllableForPlayerId at92; the
removed high-byte helper was replaced by the complete checked field. Bridge requires
SE2.14.0 and the existing APIShared0.4.12 baseline. Mod versions were not changed.
README, Fixes and the Script Extender fork were not edited.

Offline tests: actual production APIShared repair callback compiled into a private
fixture, original results0/1, suppression, original and Pre/Post observer exceptions,
nested observer tokens; actual consumer same identity, reused IDs, role changes,
replaced tasks, missing/multiple commands and competing reservations. Map switch
inside a topology frame stays balanced. Thirty-entry ownership and installed native
backend checks pass.38101 Bridge assertions;118 native differential cases/10229
checks,144 raising cases. Runtime preflights and full current native hash remain valid.
These are offline results, not a successful live game run.

The behavior fix remains disabled. After successful APIShared then Bridge driver
installation, use the same save with permanently DOWN bridge and CLOSED gate,
Gate/Fixes/manual feature active, no own moat work. Wait after map end for delivery
and both artifact completion markers. This is the acquisition milestone, not final
AI decision-fix acceptance.

Build/install completion 2026-10-08: prescribed elevated APIShared driver first,
then Bridge driver, both exit 0. APIShared public-contract guard passes; the
new observer exposes only bool/int/object data, never native pointers. Manager
identity is checked inside the existing APIShared owner before notification.
Installed/package SHA256 equality verified:
APIShared 0.4.12: 3CAA4E6975A5B45C6DE7FB9C8539FE3753A8BBC29B184CE2FDBE3BEA5D7111DB
Bridge 0.1.0: BB405815A456D254683B744D55E2C387233893C0CCA5E4EF36A7A0F3814ABA16
Bridge minimum SE 2.14.0/APIShared 0.4.12 matches the newly used current ABI and
observer contract; versions unchanged. Driver checks this APIShared minimum too.
Final code review, runtime preflights, native reference and 38101 Bridge assertions
passed. Live startup/feature-on/off acceptance remains the next game test;
consumer fixtures preserve the supplied original/effective results unchanged.

## 2026-10-10: real candidate and military suffix reference

Native SHA256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Frozen inputs and full hashes: _inspect/BridgePlanningTests/historical-20261010.
Detailed proofs, commands, scopes and outstanding gates: _inspect/BridgePlanningTests/RESULTS.md,
section "2026-10-10 real-input native continuation".

The private reference now admits the exact planning artifact15091D5F...D8872.
Calculated caller fields feed complete native candidate build10DF60, weights115B10,
availability and CF020; original complete buffers match the recorded outputs.
Both virtual cuts continue through the same native consumers and change candidate
rows/weights, then return negative CF360. The post-consumer military suffix ends
in phase5 with saved target225464; the uncut suffix ends in phase6 and matches the
whole recorded exit-player buffer. This is not whole3C2E0 entry reproduction.
Relevant tribe slots379F688/379F686/379F68A are zero. Complete wrappers3C150/3B8D0/
2B2C0 execute that actual no-task branch; active-tribe variants remain Unknown.
The follow-up2D250/2C480 calculation runs on copied fields, not recorded Post inputs.

Physical rebuild uses the complete updater slot list with the recorded updaterDirty0;
partition, occupied cells, counts and restored edges match. Do not extrapolate this
to a forced Dirty1 updater pass, earlier unrecorded heights or a live negative policy.
Current executable E49D0 owner is BugfixesAndQoL; APIShared0.7.0 is the observation
broker. Bridge still excludes both E49D0 and Fixes111C00 permanently.
The current ordinary GameplayModeGate.Update overloads are not Unity lifecycle hooks.

Fix release remains blocked: full managed candidate construction, justified complete
integration semantics, effective Gate roles/alternatives, and background costs.
Nine negative resource-ID errors have no recorded caller stack and stay unattributed.
The SE resource field ABI matches native including the manager prefix and game IDs;
temporal proximity or the known Fixes invalid-target guard is not an attribution.
No public API, runtime behavior, version, README or external mod changed this step.
No additional game recording is justified by these already reproducible inputs.

## 2026-10-10: copied candidate continuation and own table provenance

The dormant productive VirtualCandidateBuilder now translates 10DF60, its
E6AE0/E7530 floods, CF020/DB650/E9610/E3590 work continuation and CF360's
mode-0 castle predicate using copied bytes only. 2C5A0 projection, the full
Fixes histogram and 1126B0 unit-task inputs are independently calculated.
Native/managed candidate managers, seeds, selection masks, building seed
writes, all work buffers and castle-query controls match on none/703/all cuts
under the explicit reference-table hypothesis. Results remain 6/5/5 with
saved target225464: Mode0 projects an inherited target, not a new selection.
The native post-consumer suffix remains distinct from the unexecuted whole
3C2E0 entry; active-tribe branches and later formations are not claimed proved.

IMPORTANT provenance correction: 2D2E50 (64 bytes), 312620 (8 bytes) and
2E68D0 (1344 bytes) reside in writable .data, not .rdata. They were absent
from the frozen historical bundle. Complete unchanged outputs matching the
private reference do NOT establish all unobserved runtime table values.
The default historical consumer replay now returns explicit Unknown rather
than borrowing PE initial values. --historical-table-hypothesis is an
explicit conditional experiment, never policy approval. Native and backend
hash/body guards remain mandatory. No full real candidate release yet.

The existing 2C480 observer captures these three tables at its own Pre/Post
boundaries. Total unique added input1424 bytes; identical Post bytes reference
existing definitions. Stability is checked before delivery and during import.
Legacy files remain readable but lack complete candidate input coverage.
CopiedCandidateInputs never substitutes missing tables. The two-attempt,
one-planning/one-group artifact limits, 64-record/2ms publisher and 64KiB
artifact block limits remain unchanged. No new hooks/APIs/native searches.

Disassembly corrections recorded: C2300 indexes int player categories at
8574BCC+owner*4 (historical key combatClassMask); the retained90-byte view
covers all nine legal player entries, not90 combat-class bytes. E7530 at
E7673 tests the low flag byte with tile*4: the decompiler omitted that scaling.
Raw unit fields used here are manager-relative984/8FC, including its65C
prefix. Overlapping input table extents must agree byte-for-byte. Region
cache keys preserve direction and every native query counter/side effect;
the copied native-only mode0 cache is cleared for a new owner/link set.

Offline checks:150 synthetic native differential cases, over10000 checks,
32 new work-flood cases (generation wrap, early returns, directions, masks),
38101 policy/trace assertions, full physical rebuild, original artifact
hashes, actual planning baseline/group linkage, malformed table import and
missing-table fail-closed tests. Game costs are not inferred from offline
costs. Existing trace remains approximately1.87MB/min; the1MB/min live goal
is not claimed met. Nine external resource-ID errors remain unattributed.

Next concrete missing input: the three own-consumer tables above, not another
broad bridge comparison. The bounded capture is prepared and tested offline.
Behavior remains disabled; versions, README, APIShared, external Fixes and
Script Extender sources are unchanged. The installed update is passive.
## 2026-10-11: own-table candidate proof and Dirty control

Frozen source: historical-20261010-2354/manifest.json. Planning SHA256
265373B3F1745365221F82558FE6ED660D9B04F2BAE59003C48009F6EBC411C6;
group B60852790BC5EAF1EA97043FF322EDEA181EB87958F68071C993558CB09A01A0.
Both completed schema2 files validate. All three own-consumer table Pre/Post
pairs are present, stable and loaded from the artifact; coverage3/3. The
explicit private allowlist admits only this verified new planning hash.

Normal importer -> CopiedCandidateInputs -> productive VirtualCandidateBuilder
matches the full private native candidate build, weights, availability, work
buffers and CF360 query controls. Actual computed caller fields feed each
variant. Baseline full recorded candidate/stage outputs match. No PE default
or reference-table hypothesis is used. None/703/all: castle1/0/0; the native
post-consumer military suffix ends phase6/5/5, saved target225464. The434 mode0
planning candidates remain inherited inputs. Only703 changes8367 candidate,
9785 weight and9789 consumer bytes. Active-tribe and whole3C2E0 entry/preamble
execution are NOT included; later formation modes remain hypotheses.

The complete native physical rebuild includes retained updater slots and
controls; caller updaterDirty=0, path Dirty=1 are DIFFERENT controls. Native
and productive control components/counts match byte-for-byte. Both remove
one previously published occupied field163092 (301/403): flags0xB000,
outgoingEdges0, height/baseHeight8/8, buildingId0, specialId153, specialKind2.
E49D0 rejects seed via0x4A5014B1 and107160(kind2); neighboring directions do
not restore the cell. Recorded stale component1 is not an adapter mismatch.
Native generation after rebuild48; historical input47. Earlier caller height
proof is still Unknown: heights were recorded at consumer entry. No negative
live permission is inferred from this forced private control or from Dirty1.

Bridge703 disappears from indexed live-state fragments at23:55:50.734; zero
raise calls were recorded. Later negative phase6->5 is not a raised control.
Cause of the missing live identity remains unassigned. Earlier decision12,
root670552 is separately linked to group artifact11 and actual bridge movement.
46 player8 units have entry/exit evidence; observations and commands are not
interchangeable counts. Capture, delivery and file completeness all pass;
shadow computation coverage remains partial (64 results,208 skipped,3100
deferred,903 unresolved group links; no queue rejection/cancellation).

Transport changes: complete relevant path definitions use bounded32-row
colon/pipe numeric batches with exact packed bytes; invalid paths stay explicit.
Capture clocks remain own clocks; the batch envelope's thread/physical values
are NOT capture evidence. Synchronous binding/observation states retain context.
Command schema2 post rows reference an exact pre sequence only when every
input/identity field matches; result/region/search/failure/following fields stay
explicit. The4096-entry cache clears at session replacement; unmatched/changed
posts retain all31 fields. No observation or counter is dropped.
Frozen transport regression preserves decision/group chains, movement summaries,
unique commands/units, complete references and shadow totals. Missing pre refs
and truncated path bytes are rejected. Original total log9746210 ->9014842
bytes (7.5% including unrelated mods); this is a transport replay, not a live
frame/volume benchmark. Original trace9.03MB/113.5s remains above1MB/min.

Resource errors:32 negative-player calls lack caller stacks. Bridge does not
call that API. SE validates1..8 then indexes playerId-1; target field is UInt32
at resource-relative0x2BD8. Existing manager/resource prefix arithmetic remains
valid. Fixes1.26.4 siege guard at AIDetours.cs126-132 can pass an invalid stored
target after its inverted valid-target early return. This is a POSSIBLE caller,
not attribution. No external mod, APIShared API, version or README changed.

Integration release contract: existing30 own detours only, E49D0 observation
via APIShared/Main and111C00 owned by Fixes. One immutable publication must
cover player roles, Gate filters, current identity, directions, packed map and
link endpoints. Dirty or any stale/incomplete proof stays Unknown. Preserve
original entry/preamble, exactly-once original call and all side effects. Early
2D250/D95E0/D9190, CF360/CF400 and later3BD50/formations need separately proved
input/output contracts before a result/output replacement. Current proof covers
candidate continuation and mode0 castle/suffix, NOT complete live integration.
No result overwrite is installed. No additional broad game run is justified.
Next work is the remaining entry/formation and publication contract on existing
inputs; request new data only after a concrete missing input is demonstrated.


## 2026-10-11 military entry and formation contract review

The full hash-bound private reference now retains 77 complete native bodies.
The thirteen newly included bodies are 2FD40,3CF20,3CAC0,3CE40,3FE50,3CDC0,
2A6B0,3B450,30E90,3BD50,79C0,187E60 and2FC80. Their unsupported side-effect calls
remain explicit guards. No permissive command/search stub was added.

Full helper differentials: 512 strength/age/phase/overflow cases (2FD40),
256 signed coordinate/overflow cases including all four metric writes (79C0),
eight alive/identity leader lookup cases (187E60), and eight whole-player
tribe identity cleanup cases (2FC80), including its row8 exclusion. The historical own
phase4 entry also matches 2FD40, result0. This is a helper proof, not a full
3C2E0 entry or active formation replay.

Important new provenance finding: BOTH military class arrays 2C8040 and
2C80E0 (11 two-int rows,88 bytes each) are in writable .data. The private
constant reader rejects them. 3CF20 uses the former for tribe updates;
2FC80 and3B450 use the latter for identity cleanup and ordered group movement.
Native full3BD50 initial selection uses unsigned penalty grid53FB9D0,
79C0's MAX(dx,dy) output, strict first-minimum under100000, followed by
107970/DA590/EA3D0 side effects. A phase4 mode0 projection is NOT that initial
selection. 3B450 may issue a first move before its caller's CF360/CF400 check;
its return0 exits the caller. Filtering only those later castle checks cannot
prove that no command has already escaped. 30E90 can preserve/assign building
work before the alternate formation branch. No late movement veto is installed.

The original 2354 artifact lacks decision-time leader maps3A0F9F0 (18 bytes),
3A0FA04 (36 bytes), both writable class arrays, entry configuration and caller
heights4DDD350/4E2B870 (320800 bytes each). Consumer/pre copies are later
observations and cannot fill these gaps. For recorded lord4, the exact separate
configuration accesses are366D5C8(int phase4 delay),366D6A8(int first-group
count),366D6B0(byte role flags), plus3665FBC(int global mode). The config5
section assembles lord/delay/count/flag/global; it is NOT a contiguous20-byte
memory view at366C210. EntryIdentity4 is observer provenance, not a native RVA.
The CLI --historical-military explicitly reports necessary-input gaps and never
claims completeness when those gaps disappear: side-effect/input closure and
later active formations remain separately unproved.

Existing passive3C2E0 observer now captures those small own-entry inputs,
including session/root/entry clock/thread. Existing2D250 observer captures own
caller heights independently of later consumer heights. Added copied payload
is641882 bytes before exact deduplication per successful bundle; two-attempt,
one-plan/one-group,64-record and64-KiB publisher limits remain unchanged.
No new hooks, game members, APIShared APIs or native searches were introduced.
The additive schema2 importer preserves old files and rejects partial new input
groups, wrong root/session/thread/time, wrong lord configuration and malformed
heights. The two-artifact cap is tested without weakening the productive cap.

This does NOT retrospectively repair historical input completeness, or capture
an entire active phase6 invocation. Whole entry/unit/tribe/configuration closure
and same-decision formation provenance must still be proven before activation.
The bounded additions address identified gaps only. They do not authorize a
new broad game test or negative live policy; behavior remains disabled.


Final offline review 2026-10-11: 150 native differential cases/12114 checks,
including the784 military helper cases, and32 native candidate flood cases pass.
Policy/observer suite38102 assertions passes. Current historical baseline,
703/all variants and complete native/managed physical control still pass in
their explicitly bounded scopes. Original plan/group hashes remain unchanged.
New entry/height artifacts round-trip; wrong root and partial entry groups are
rejected with valid payload hashes. Two-artifact cap remains enforced.
Second code review, ownership/Runtime/JSON/lifecycle/Assembly/CRLF/workspace
checks pass. In-memory source compilation passes for all32 Bridge Runtime and
42 test sources against BOTH current APIShared source and installed assembly;
no Runtime DLL was manually emitted or copied.

Prescribed elevated Bridge build.bat was attempted once at00:38:09 and safely
stopped before compilation/installation: APIShared build proof is stale because
parallel Assassin sources were modified at00:31:42. No build proof was bypassed,
no foreign APIShared edits or build were performed. The driver changed no
package files. Final read-only inventory finds no installed Bridge plugin folder;
its removal was not performed by this task. Build log: military-final-build.log. The external APIShared
package must first be completed through its own authorized build driver; only
then can the reviewed Bridge driver be retried. This is an installation gate,
not a source compatibility failure. No new game start was performed/requested.
Versions and README remain unchanged; live behavior fix remains disabled.

## Offline acceptance of 2026-10-11 14:02:30–14:04:06

The frozen inputs are in `_inspect/BridgePlanningTests/historical-20261011-1402`.
Full log and process section SHA256:
80845EE9EEC531C5B2A80F35F18F1FEDE2A5722827FC84042731CD688C549939.
Planning SHA256 E1FDDAD75696C89749BCD02D7707CCE06CB2A0C95B852F28715268FC182A474E;
group SHA256 A2453E0213E3DC442086736C9FBD8098EF679CEF2CD70366997DF7D788EBF891.
Only the exact planning hash was added to the private allowlist; native/backend,
format, complete input and identity checks remain enabled.

The actual continuous 2C480 candidate/weight/availability/work calculation matches
all captured unchanged outputs. The post-consumer native suffix preserves target
225464 and phase6. With only703 raised, 8600 candidate,10029 weight and10033
consumer bytes differ; CF360 becomes0 and the audited suffix yields phase5,
without a new target selection. All hostile bridges:8641/10076/10080 bytes differ.
The 434 mode0 candidates remain inherited inputs. Seed/distance changes for703:
4000/34878. These are not proof of executing the complete 3C2E0 entry or phase6
formation. The suffix excludes the 2990 map observer and entry preamble.

Full private E49D0 including relevant building updaters matches the managed
physical control for the entire partition/count grids and concrete endpoints.
Occupancy delta0; native generation46. This planning input is Dirty0. The later
group input is Dirty1 and originates at stored-path observation, not command
entry. Do not transfer its values backwards or authorize a negative policy from
its geometric result. Every effective policy remains Unknown; behavior disabled.

### Exact remaining entry inputs and timing

Capture before 3C2E0's entry preamble, in its own session/frame, before 3CF20:

| Tribe | Expected Global-ID | First identity read RVA / bytes |
| --- | --- | --- |
|4332|2426899|0x83AECB4 /4|
|4404|2425918|0x83CC2F4 /4|
|4324|2427508|0x83AB874 /4|
|4364|2416650|0x83BBDB4 /4|
|4340|2426333|0x83B20F4 /4|

These identity reads only begin the necessary tribe contract; validated live
records and audited reachable accesses are required, not just these four bytes.
Target player1 Lord unit93 requires own entry reads 0x6803340/4 (Global-ID),
0x6803334/2 (alive),0x6803548/2 (state) for187E60. 3CE40 requires quota
0x366D620/4. Existing entryConfig5[2]-0x2F8 is the 3B450 formation count,
not the separate -0x380 quota. Do not reinterpret the captured schema.
3FE50/2A6B0 scan all9999 unit slots: an earlier manager image at0x67E8400,
11681628 bytes, is necessary; a later consumer image or high-water subset is
insufficient. 126020 unit membership side effects and special-engineer counters
0x2EB2CCC/0x2EBAA04 + attacker*0x177BC also need their own entry provenance.
Configuration/side-effect call closure and later formation remain separate gates.
No broad replacement capture was installed in this step. A bounded coherent
own-entry capture must be prepared and offline checked before requesting a test.
An unchanged additional game run cannot resolve these missing fields.

### Bounded transport and review

Publisher-only packed-batch schema1 retains every original envelope and detail;
max16 rows and64KiB uncompressed data. Deflate Fastest/Base64 plus SHA256 allows
exact offline reconstruction. Readers validate extent/hash/count and reject
corrupt or truncated payloads; historical plain logs remain supported. Readiness,
interval, artifact and session delivery markers remain plain. Inner timestamps
are the original observation times; the outer batch is only a transport envelope.
No new hooks, game reads, APIs, searches or behavior changes. The existing static
publisher,64-record render limit,2ms target and64KiB artifact blocks remain.
Ten-second interval-transport-cost measures encoding separately; its time is
also included in drain time, so those totals must not be added together.

Frozen production codec replay:6784342 ->2481749 Bridge bytes including prefixes,
63.4% reduction, approximately1.55MB/min for this changing run. The overall1MB/min
goal is not yet met. Stable production fixture:2118706 calls/36923 commands,
15242 bytes including prefix allowance; raised fixture169938 bytes. Offline
encode/decode cost about163ms for the whole frozen file is not measured game cost.
Exact analyzer semantic records, references, chains, movement and delivery match.
27 external resource errors have no recorded caller (invalid positive values
570018048/570018640); source/ABI checks do not establish provenance. External
mods remain unchanged. The Bridge has no resources lookup at those call sites.

Second review and regressions:150 native differential cases/12117 checks,
38110 policy/observer/transport assertions; actual NativeX64 contracts and30
private owners retained. Installed APIShared/source signature compilation passes
in memory. Previous2354 candidate fixture passes; older1833 full candidate replay
correctly refuses its missing own consumer table instead of using PE defaults.
Full historical transport regression and corrupt/truncated delivery tests pass.
Versions, README, public APIs and external mods remain unchanged.

### Own military entry capture and offline controls — 2026-10-11

Frozen historical process: historical-20261011-1655/full.log, SHA256
0274897A1CC57E84B3CCF8F9458DBA3FD6426E5B3C9527EB66FD85BF3778C086.
Planning SHA256 C129673AA1F7982F7732A456421AA801FB9EAC4B5B45092C3EB48A60039420D2
is explicitly approved; native/backend/content gates are unchanged. Two delivered
sessions are separate; the second is not a raised-703 control. Baseline full
2C480 candidate/weight/work replay matches, including the recorded post-consumer
suffix. Only703 and all-unpermitted variants change that suffix from phase6 to5,
while saved target225464 and434 inherited mode0 candidates are not a new selection.
This does not execute the full military entry or later formation closure.

Complete native and managed physical control grids/counts match. Against the
older Dirty1 published grid both remove tile117804 (flags0x40008000, directions0,
height0/base8, building0). Native start predicate excludes it; no edge reaches it.
There are two partition-mapping conflicts, first206738. Historical negative
policy remains Unknown; a matching copied rebuild does not make stale publication
valid. Dirty0 partition validation remains strict.

The existing3C2E0 observer now captures up to two own player8 phase4 attempts:
unit manager0x67E8400, 11,681,628 bytes (all9999 searched slots plus native prefix),
tribe manager0x7CC6720, 7,524,026 bytes (all memberships/identities), nine AI player
records, separate3CE40 quota at0x366C210+lord*0x5E4-0x380 and two engineer counters.
Managers, controls, class/leader tables, map token and own player are rechecked
before the original call. Source session/root/thread/clock remain distinct from
later consumer inputs. Entry input version1 is additive in schema2; old originals
remain readable and missing own inputs remain Unknown. At most one planning and
one associated group artifact are delivered; no new hook, API or Vanilla search.
Private native119F90/126020 complete bodies join the audit (79 reference bodies).
Sixteen full-memory membership cases match native; membership is only a preamble
side effect, not complete entry/formation execution. Formation group observations
remain later stored-path observations, not command-entry snapshots. Unknown search
or side-effect callees remain guarded and cannot be replaced by recorded outputs.

Publisher Deflate/hash warmup uses synthetic data before publication. Interval
metrics include maximum encode, drain and whole Deferred publisher render costs
and over-budget counts, with invariant decimal formatting. Whole-render scope
includes shadow/artifact/snapshot work;2ms is a measured target, not a hard promise.
Existing64-record/64KiB bounded outputs, counters and delivery markers are retained.
Full-entry capture is bounded once/twice, not a repeated per-command scan; its
actual game cost is not inferred from offline fixture costs.

Current regressions:150 private native differential cases/12243 checks,
including capture/write/import, Dirty0/1, full-manager stability, attempt budget,
identity and legacy validation. All original files remain unchanged. The live
originals lack own full managers; the new recording fields cannot be reconstructed
from later consumer copies. Full military entry and formation remain separate
release gates. Behavior fix disabled; versions, README and external mods unchanged.

## Gate-front approach and sequential consumers (2026-10-12)

Scope: passive diagnostics only. Behavior policy remains disabled. No new hook,
public API, search, physical write, version change or external-mod modification.

Latest frozen process: full.log SHA256
DC30CEC51F99B5850069A17C5B6140AF5EDFA74AD594E22EFE94DCEC44C580DE.
See historical-20261012-2316/provenance.json for exact process/session wire hashes.
Session1 is delivered; session2 has neither end nor delivery marker. File lines
are intact. Two session1 missing command Posts correspond to two suppressed
originals in the same epoch's event summary; missingPost=0. The installed
SkipOriginalFunction contract emits no Post for a suppressed original. New traces
count commandSuppressed separately. Capture, event lifecycle and delivery are
separate evidence.

The two real consumer operations 644400 -> 644472 (root644375) and
3743313 -> 3743381 (root3743288) were sequential, not nested. Recording now
retains first consumer/* and second consumer2/* plus additive sequence version1
and completed count. Each keeps its own Pre/Post operation, root, arguments and
clock. Children inherit their own consumer parent. Identity, ordering and both
consumer capacities are validated on import. A third consumer or real nesting
rejects the bundle with an explicit coverage reason. Two attempts and one planning
plus one group artifact remain the maximum. Legacy schemas remain readable.

Private-memory native execution now runs two consumers consecutively with actual
computed memory flowing between them. Capture/write/import and local handoff
checks cover both. Productive local-stage reports explicitly do NOT claim full
intervening military branch replay. Recorded outputs are comparison values, not
substitutes for that missing computation. Policy remains Unknown.

Structure audit: bridge-melee-audit.py checks 22 complete installed function bodies
against the complete current hash, supplementing the 122-function decision audit.
2C620/2C710 choose building IDs; 30E90 preserves/sets the target and GlobalId at
native Tribe manager+tribe*688+64C/+650. 199C00 queues the contextual tribe order.
This target is distinct from the unit-target field. The existing route publisher
now observes the stored building target, validates alive/GlobalId twice and
connects it to unit/global, binding, decision, path, endpoint, AIState and task
field. No lookup is made for ID0; no pointer or span is retained. It only runs on
existing bounded full-route observation scans, not every movement callback.

Path classification is gate-footprint-observed, deck-endpoint-approach,
deck-passage-without-parent-footprint, unknown-parent or incomplete. Ending on the
deck is not lateral passage. None proves attack execution. Context/segment tiles
are NOT claimed to be validated melee fields. New records explicitly retain
attackEvidence=not-observed and permissionEvidence=requires-effective-gate-policy.
The copied-only melee aggregate allows any proven reachable attack field,
returns Unknown for missing fields/unknown routes and permits NoRoute only when
the complete candidate set has no reachable alternative. It is not live policy.

Resource errors: 178 occurrences of732351152 and10 of732350560. Installed
BulkAIDetours and FixesAIDetours/Preferences were decompiled and retained. Known
resource paths include hovel event player, siege callback player/target and
preference lookup player. The Bridge source has no resource API call. Its audited
V2/V3/R2/L3 wrappers forward original parameters/results unchanged; copied native
fixtures include both invalid values and original-once exception isolation.
There is no runtime caller stack in this log, so neither Bridge nor an external
owner is causally identified. No resource values are replaced and no error is
suppressed. External files remain unchanged.

Realistic codec replay: all24697 original decoded trace envelopes/fields retained;
24090 records packed. Warmed offline encode145.7ms, decode118.7ms total;
max encode0.922ms, max decode0.963ms; GC0/1/2=67/4/2. This does not explain or
exclude live 33ms publisher spikes; game scheduling, logger/I/O and GC remain
unattributed. Existing render/64record/64KiB budgets and maxima remain. Current
live volume0.44/0.37MB/min already satisfies the unchanged-background target.


Next: see _inspect/BridgePlanningTests/MELEE_CAPTURE_20261012.md. The gate-front behavior fix is still disabled; the next run records the repaired sequence, not a behavior test.

Installation completed after game closure (2026-10-13 00:04:44): the prescribed elevated build.bat retry passed all preflight/regression gates, compiled with zero errors and installed successfully (exit 0). Local and installed DLL SHA256 match: 9FDAE7A173304E414D80E31E602AF9F5227D5A19CDFF8472CE0E56DEEA5467CE. Installed info.json also matches; version remains 0.1.0. Transcript: _inspect/BridgePlanningTests/melee-final-build-retry.log. The earlier game-running abort is superseded. The behavior fix remains disabled.

## Supplemental drawbridge routing acceptance, December 2026

Paired run 191 used Pathfinding 31d136dc7 and APIShared d65b5551 on
`Drawbridge-Regular-Portals.map` with one occupied native portal slot.
Both peers reported native misses and supplemental routes in both
directions for the north and south landings. The same unit crossed the
north deck on both peers, with deck contact at tick 383 and arrival at
tick 395. The other directions were queried. Both peers quit with zero
mod failures or desyncs and the test runner verified restoration.

In local skirmish run 035, the normal 60-minute Peace Time timer was
active throughout the test. Spearman 43/1432 captured gate 114/1357 at
tick 229. Protection was applied to that actor after capture. He crossed
deck 119/1363 on both legs and reached (378,285) and (407,280) at ticks
336 and 700. The result covers the protected skirmish scenario.
[Run 035 evidence](evidence/drawbridge-peace-time-2026-12-09.json)

Host run dbstress-7144db23 loaded the same `test_stresstest5.sav` in both
arms with 20 of 199 native slots occupied. The three fixed queries
returned 0,0,0 with the setting OFF and 2,2,2 with it ON. The runner
passed eleven steps and verified the host restore. Those measurements
cover the qualifying queries with ordinary portal occupancy.

Saturated multiplayer run 178 reached 199 live records. In the host
dump, the native region query overwrote its stack cookie and caller
return slot with region data. 195 records shared their two primary
endpoints within each record. The damaged frame leaves the exact
upstream caller unresolved. Single-player run 015 completed an owner's
round trip with 199 occupied slots, so occupancy alone cannot establish
a safe admission threshold. The supplemental graph runs after the
original query. Direct native callers also exist outside the managed
reachability broker. Saturated multiplayer validation remains open,
and supplemental routing is disabled by default.

On 14 December the integrated Pathfinding 0.1.22 and APIShared 0.88.2
passed the editor comparison on the original `test_pathfinding.map`.
All three Player 1 knights reached their assigned tiles after one
click in each of the two deck tests and the west-side land test.

## Saturated native search correction, 14 December 2026

The integrated 0.1.22/0.88.2 query reproduction in paired run 238 returned
zero for 13->16, then aborted inside the original E2610 reverse query
16->13. Allocation was still exactly 199 live records; the rebuilt gate
had portal ID zero. [The completed FIFO audit](PORTAL_TABLE.md#region-search-fifo-capacity-confirmed-2026-12-14)
identifies the independent 200-int search buffer and retained second-phase
tail as the overwrite mechanism. Limiting record allocation to 199 does
not bound those writes. E2F60 has the corresponding single-phase risk.

APIShared 0.88.3 repairs both searches after their original record
admission. It uses a 400-int per-call FIFO and resets it between phases;
small queries replay the original instructions. Native filters, search
order, result fields, counters and the original register/cookie exits
are retained. Pathfinding 0.1.23 requires this API version. The isolated
full-function regression executed 46,006 native/model comparisons.
Paired live runs 239 and 240 each completed 192 formerly crashing main
queries per peer at 199 slots, then failed the separate supplemental
route qualification. The fixture inspected the replacement only twelve
ticks after a direct native rebuild, which can precede the forty-tick
policy safety refresh; run 241 waits for the actual guarded publication with a fixed
three-second deadline instead of assuming elapsed ticks imply readiness.
These intermediate failures are retained in the acceptance evidence.

Run 241 completed the saturated multiplayer acceptance on both peers.
Each repeated 192 formerly crashing native queries, then issued the normal
move with exactly 199 occupied records and replacement gate portal ID zero.
Both reported order tick 324, deck contact 679, arrival 703 and table hash
033EFB6264E1FA7B. The runner compared the observations exactly, found no
mod failures or desyncs, and verified restoration on both computers.
Guarded publication was ready before the order; the earlier twelve-tick
qualification failures are superseded by this observed-state precondition.
The 0.1.23 default enables supplemental routing, replacing the disabled
default stated in the historical saturation section above. The tested
0.1.23/0.88.3 package pair was installed on the local host after restoration.
Acceptance and installation evidence: `.work/a/drawbridge-saturation/001/fix-verification.json`
in the workspace, with the original paired logs under `.work/a/paired/241`.

## Central startup troubleshooting control, 14 December 2026

APIShared 0.88.4 adds a default-enabled local startup preference for the
region-search capacity correction below the existing Workshop Mod Options.
Turning it off skips both installers before any capacity hook publication;
consumer activation cannot override it. The emitter and search behavior are
unchanged. BugfixesAndQoL 1.0.263 lists the general Vanilla fix; it and
Pathfinding 0.1.24 require APIShared 0.88.4. Both consumers remain independent.
Three local acceptance starts verified protected, original and protected native
bytes, real checkbox persistence and immutable running state. Consumers were
explicitly reactivated in every arm. The German page was visually verified and
test preferences restored. Evidence: `.work/a/native-fix-settings/001/verification.json`
in the workspace. The earlier multiplayer algorithm acceptance remains unchanged.
