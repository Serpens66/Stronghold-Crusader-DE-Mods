# Recruit Transformation and Rally Tracking [Scope: Vanilla + mod integration]

## Provenance

- Native SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
- The generic function names remain `candidate`; the field and control-flow claims below are confirmed for this binary by static data-flow analysis and the BugfixesAndQoL runtime trace from 2026-09-17.

## Recruitment entry points

- Mercenary recruitment at RVA `0x1819D0` and European recruitment at RVA `0x190CA0` select an existing type-1 unit slot. They store the requested type at manager-relative unit offset `+0x922`, set AI state `0x6D` at `+0x918`, and return the unchanged one-based unit ID.
- The slot's owner and GlobalId remain its identity throughout the recruitment transformation. `0x117000` performs the associated tribe/notification work; it does not allocate or return a successor slot.

## Transformation completion

- Type-1 dispatch handler RVA `0x12A8F0` advances the `0x6D` transition for 33 updates. On completion it sets the same slot's AliveState at `+0x6E4` from `2` to the transient value `4`, retains the requested type at `+0x922`, and leaves the slot type at `1` for the remainder of that update pass.
- Unit update orchestrator RVA `0x182B00` processes AliveState `4` through RVA `0x195D10`. That function restores AliveState `2`, restores the queued AI state, and calls RVA `0x19A240` with the value from `+0x922`.
- RVA `0x19A240` initializes the requested target type in the same unit slot by writing `+0x6E6` and the target type's dependent fields. There is no successor-ID handoff.

## Consumer contract [mod integration]

- Per-unit consumers that formerly had an outer `AliveState == 2` gate must skip all feature logic while the slot is in State `4` without invalidating identity or feature-owned tracking. Unit deletion remains a separate event/state transition.
- BugfixesAndQoL rally tracking is therefore keyed by the unchanged one-based unit ID plus GlobalId and owner. Its native cadence fastpath must replay Vanilla for every non-alive state and resume validation when the same slot returns to AliveState `2`.
- Observed trace: all affected recruits reached the cadence hook 33 times as type `1`, AI state `109 -> 0`, TransformType unchanged, and AliveState `2 -> 4`. Clearing tracking at that point prevented the final target type from receiving its rally animation and speed bonus.

## Natural employment before completed transformation, 27 November 2026 [Vanilla facts]

The canonical native hash above was freshly rechecked against CURRENT.json.
Complete190B30/B62D0/B6340/C9550/C98A0 and their CEF00/B6890/
C5990 hiring chain were read on that image.190B30 selects an existing
eligible living Peasant, records employer990/9C0 and Home992/994,
queues the desired type922 and publishes AI109/fade986=0100/work9CA=1.
B62D0 immediately records employee ID/global in building1FA+slot*2 /
204+slot*4 and unit employee-slot9EE/employer9F0. Genuine employment
can therefore already exist while the unit is still type1/Peasant.
The33-update109→Life4→195D10/19A240 chain above then completes the
type change in that same identity. Mine-specific B6340 requests type31
Miner1 in slot0 and type32 Miner2 in slot1. Employment alone does not
prove that either transformation has already finished.

C9550 validates positive employee ID, life other than0/3, matching
employer9F0 and recorded employee global. It does not require the final
worker type and does not reject transient Life4. C98A0 clears invalid
employee ID/global pairs, recounts employees and updates vacancies under
the building's required-worker/pause/type gates. Thus deleting an original
employee can expose a vacancy, but does not create its replacement.

CEF00's ordinary hiring branch is gated by native player/state/mode;
mode6 is excluded and mode1 does not enter that branch. B6890 collects
live owned positive-vacancy buildings, excludes types8/9, refreshes their
access and requires a nonzero player-specific PCL route toward the
player's reference component. C5990 orders candidates by building332
and BFB50/B8DA0 priority. B6340 subsequently assigns available Peasants.
Eligibility, reachability, a Peasant and a later hiring opportunity remain
necessary: no immediate or unconditional reemployment is implied.

Audit provenance: current-hash function records and
.work/a/rescue-farmers/001/REVIEW.md; pending employee transformation
was independently checked in .work/a/rescue-mine2/001/REVIEW.md.
No generic removal API, completed replacement gameplay test or job/cargo
transfer to the new employee is established by this employment contract.

## Removal, population recount and conditional migration, 27 November 2026 [Vanilla facts]

On the same freshly verified canonical image, complete1869C0 and its
186C20/19A5D0/186AD0→186AF0 chain remove hover counting, group/
selection membership and tile occupancy, clear the0x490-byte unit record
and1000-byte path, and release its auxiliary bookkeeping.186C20 is a
hover-counter operation, not population cleanup.182B00 processes Life3
through1869C0 before invoking the normal type handler. No goods/cargo
refund, worker respawn or immediate hiring occurs in this removal chain.

Surviving units contribute to per-owner counters18379AE54 and, through
type table3223D0,18379AE48. CDB20 derives player population+2180
from the normal recount (+84−217C−2174−53C and validated NPC
adjustments). Clearing a unit is not a synchronous population-decrement
or a direct instruction to spawn a Peasant.

Complete D2C40 advances normal migration from popularity+60 through
increment+70 and progress+6C, requiring progress>=4000 for arrival.
The positive branch requires KeepID+94, DoorID+1D4, population+2180
below housing+74, player/state/mode eligibility including+2210/+2244,
and idle Peasants+8C<24 or the explicit native option exception.
It calls17FEF0(type1) at the actual KeepDoor coordinates and resets
progress to2000; allocation may still fail. Low/negative progress has
its separate emigration branch. D1AD0 schedules ordinary migration only
outside modes1/6 and CEF00 hiring at periodic slot95/200.

Existing free Peasants may be assigned before a new migrant is needed.
Neither deletion nor a vacancy guarantees immediate replacement. The
exact subsequent physical KeepDoor-to-campfire movement and alternative
disband/unassignment chains were not closed by this audit; they must
not be inferred as an interchangeable public deletion/recycling API.
These are static contracts, not an executed general removal test.

## Additional civilian employment and completed target fields, 27 November 2026 [Vanilla facts]

Canonical DLL SHA-256 was rechecked as
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Complete B6340/190B30 and the actual Int32 employment table at RVA
0x2E4E20 confirm four ordinary Peasant-employment types beyond the
nineteen human production/travel types listed in the earlier worker audit:

- Building type22 (Inn) requests unit36 (Innkeeper); building23 requests
  unit34 (Healer, the Apothecary employee).
- Building types36/37/38 request unit33 (Priest). B6340 handles the
  multiple employee slots for types37/38 explicitly; 0x2E4EB4 and
  0x2E4EB8 both contain33.
- Building70 (Waterpot) requests unit53 (Fireman); its explicit three-slot
  branch loads53 from0x2E4F38. This is not a claim that every Well has
  the same employment contract.

The actual installed SE enum values match: PRIEST33, HEALER34,
INNKEEPER36, FIREMAN53. MONK37 and BEDOUIN_HEALER79 are different
unit types, not these employment roles. Ox9 is also different: AD180
allocates it through17FEF0 and records tether2C8/2C4 ID/global. It is
not produced by assigning a free Peasant through190B30.

Complete1819D0 and190CA0 publish the paid recruit's target922 and
AI109 before returning to their caller.1819D0 has an optional19BA40
relocation after922 but before109;190CA0 publishes109 before its
optional relocation. An arbitrary nested callback is therefore not the
same admission boundary as the next normal simulation tick.195D10
reads922 and calls19A240; neither complete function clears922.
A completed worker can retain its old target type. Requiring922==0
for completed workers is not justified by this transformation contract.

C60F0 invokes C98A0 before the current building's type handler.
C9550 already rejects a Life3 employee before1869C0 has cleared its
record. This handles the ordinary employee ID/global slots; it does not
prove immediate cleanup of every auxiliary production registration or
animal reservation. In particular158780 Cow4 validates Tanner global
and8F8, not Tanner Life3. Cow5 has its separate1001-update timeout
into6. No universal immediate cow-release operation is implied.

## Script Extender deletion and simulation boundary, 27 November 2026 [mod integration]

Dated implementation evidence, not a permanent SE-version requirement:
installed SHCDESE2.14.6, MVIDcb76e769-44b6-4d35-9cbd-311dcdcb6c6c,
SHA-256904F735ABAE1843D2FAA2C0229F060C129F0C4C455DB0EB5E9503019DAA3F61D.
The actual assembly IL for GameUnitManagerAPI.DeleteUnit/DeleteUnitSafe
and the corresponding local source were checked. Native behavior above
remains bound to the canonical native hash independently of this snapshot.

DeleteUnitSafe uses TryGetUnitById and writes only
AliveState.MarkedForDeletion (Life3), then returns true. The lookup proves
array bounds/pointer availability, not a living unit or unchanged global.
The caller must establish the actual life, owner, type and global itself.
True means marked, not removed, refunded or replaced. No deletion event
is raised synchronously by this marker method.

DeleteUnit instead calls BulkUnitDetours.c_game_unit_delete_hook_impl
synchronously. That wrapper raises OnUnitDelete Pre, invokes the native
Original only when SkipOriginalFunction is false, then raises Post.
UnitDeleteEventArgs.UnitId is get-only; its public API does not permit
regular ID redirection. A Pre veto prevents both Original and Post.
The wrapper has no own transactional exception/finally guarantee.
The normal182B00 Life3 call also reaches this installed SE detour;
marking does not bypass later observers or their veto. Never infer
completed removal from DeleteUnit's ignored return or a Pre event.
The SE tribe-remove detour used by19A5D0/123EA0 forwards to its
Original without raising a separate public removal event in this snapshot.

BulkTimeDetours' existing synchronous context callback invokes
StrongholdFrameProvider.Tick in the CDE60 time section, before the
subsequent D1AD0 player, C60F0 building and182B00 unit passes;
CDB20 recount follows the unit pass. A marker set at that normal
pre-pass boundary is consequently consumed before the target's normal
movement/type handler. This is not permission to remove synchronously
inside a construction, recruitment, move or delete callback. APIShared's
SimulationTickEvents adapts this source with mission/clock checks and
per-registration exception isolation; that adapter is external to Vanilla.

Source anchors: shcde-script-extender/src/SHCDESE.BepInEx/API/
GameUnitManagerAPI.cs (DeleteUnit/DeleteUnitSafe/TryGetUnitById),
Detours/BulkUnitDetours.cs (c_game_unit_delete_hook_impl),
EventAPI/Units/UnitDeleteEventArgs.cs, Detours/BulkTribeDetours.cs,
Detours/BulkTimeDetours.cs and API/Components/Timer/
StrongholdFrameProvider.cs. No runtime deletion/replacement test is
claimed by these static contracts.

## Migration table and public resource aliases, 27 November 2026 [Vanilla facts]

The canonical DLL was freshly rehashed against CURRENT.json as
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Complete D2C40 and its D1AD0 sender were rechecked. D2C40 selects the
Skirmish/nonzero-mode growth table at RVA0x311E50 using integer
popularity/500. At popularity10000 this is index20: RVA0x311EA0 contains
little-endian bytes28 00 00 00, the signed Int32 base increment40.
Its existing positive-growth option gates (including0x87EE314 and, in
mode99,0x87EE2F4) may double that value before storing the effective
increment. The table value alone is therefore not a live increment proof.
The cumulative progress at player+6C and the effective signed increment
at+70 are separate fields; arrival still needs the previously documented
4000 threshold and all ordinary eligibility/allocation checks.

### Public resource reader mapping [mod integration]

The actual public Script Extender GamePlayerResources names are historical
aliases: UInt32 r_PeasantSpawnProgressRequired is cumulative native+6C;
Int32 r_PeasantSpawnProgress is effective increment+70. The structure has
stride0x583C and no building/unit header subtraction. The public
GamePlayerManagerAPI.TryGetPlayerResourcesById validates the player1..8
and nonnull array, then returns array[playerId-1]; initialization places
that array at playerManager+0x1343FC. D2C40's initial pointer
playerManager+0x13446C equals this first resource record+70; its[-1]
and[-4] accesses are+6C and+60 respectively. Current installed SE metadata
confirms both public field widths. No raw player pointer or counter write
is required to read the ordinary migration progress through that API.

Reproduction: CURRENT-filtered full function queries D2C40/D1AD0;
canonical PE.get_data(0x311E50,84) decoded as21 little-endian signed
Int32 values, element20=40. Managed evidence is GamePlayerManagerAPI.cs
PLAYER_RESOURCES_OFFSET/constructor/TryGetPlayerResourcesById and public
GamePlayerResources.cs fields60/6C/70. These static facts do not establish
a particular earlier run's unlogged initial progress, effective option,
first arrival time or completed removal/replacement outcome.


## Auxiliary worker bindings and ordinary AI hiring, 27 November 2026 [Vanilla facts]

The installed canonical DLL was freshly hashed against CURRENT.json:
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
The statements below are confirmed static contracts, not completed removal
or replacement game tests. Offsets are native manager-relative: building
base plus ID*0x32C (typed view begins at +0x5C); unit base plus ID*0x490
(typed view begins at +0x65C). Building and unit IDs are one-based.

### Persistent employment versus per-pass heartbeat IDs

CDE60 runs C60F0 building maintenance before 182B00's unit pass. C60F0
calls C98A0 before the live building type handler. For eligible, unpaused
employment buildings C98A0 validates persistent employee WORD IDs at
1FA+2*slot and DWORD globals at 204+4*slot using C9550. Life0/3,
wrong employer9F0 or a changed global invalidates that pair; transient
Life4 is accepted. The removed pair is cleared and vacancies recounted.
Paused/nonemployment/deleted buildings do not promise this same cleanup
cadence, and neither validation nor vacancy creation guarantees hiring.

A different four-WORD array, native214/216/218/21A (typed1B8..1BE),
is cleared by C60F0 AFTER its live building handler. Subsequent unit
handlers republish IDs into it; there are no paired globals in this
heartbeat array. Miller1377C0 writes214+2*unit9EE on every handler
entry. Miner1 14D6F0 and Miner2 14DAC0 write it only from AI1.
MineAD540 reads214; Miller buildingA43C0 counts214/216/218.
Thus an old heartbeat can legitimately remain visible before its next
building pass, even after the employee was marked Life3. That pass can
read the old heartbeat once before C60F0 clears it; Life3 is consumed
by182B00/1869C0 before the worker can publish another heartbeat.
AD540 may even finish its existing animation and credit one ordinary
local iron in that first pass. This is native building continuation,
not a replay or goods refund by the removed worker. Assertions about
retirement must observe actual complete passes and original lifetime;
synchronous zero immediately after a marker is not a native invariant.

### Mine producer and carrier visibility

B6340 hires Miner1(type31) in employee slot0 and Miner2(type32) in
slot1. Miner1's14D6F0 AI2 validates188340 arrival and C9080 workplace
contact, then196F80 hides/unlinks it before AI1. Its AI1 branch only
resets animation and publishes214. It has no ordinary AI1-to-visible
return branch. The main182B00 employer-invalid/paused path instead
stops and eventually publishes transient Life4, target922=Peasant,
clears Home990 and unhides via187200; that is a transformation, not
an ordinary visible active producer. AI110/death paths are separate.
Therefore a visible original Miner1 AI2 can prove persistent employee
retirement, but is not proof of active214 cleanup. An active hidden
Miner1 and a visible ordinary Miner1 are distinct cases.

Miner2's14DAC0 AI2 also checks188340/C9080 but enters AI1 without
196F80. Its visible AI1 increments908; after20 updates193F10 checks
physical workplace contact. Failure refreshes Home access through
19B930 and schedules AI2, or marks Life3 when refresh fails. At contact
it selects AI5 when local iron is empty or AI3 otherwise. Regardless
of that transition, the same AI1 handler tail publishes214+2*9EE
(slot1 normally216). This allows a genuinely visible active heartbeat
without any fabricated hidden-state change. AI3 commits a store route
before taking native mine inventory and yield; AI4 uses physical
C9080 contact before storage credit. 193A70 updates per-unit work
statistics, not an external shadow actor. No independent Mine2 shadow
object follows from these paths.

### Miller's separate active production client

Miller1377C0 additionally acquires buildingWORD21C (typed1C0), a
single active production-client ID without a paired global. AI4/6
may acquire it after arrival when21C and production phase178 are
free, then enter AI5 and hide through196F80. AI5 republishes21C;
when phase178 reaches3 it clears21C BEFORE entering AI7 and
196FD0 unhide. BuildingA43C0 independently clears21C when the
referenced actor is not Life2/type15/AI5, resetting phase178 on the
invalid-client branch. Consequently a visible Miller can prove its
persistent employee and214/216/218 heartbeat cleanup, but does not
by itself prove retirement of an active hidden21C client. Another
real Miller may naturally occupy a client or heartbeat slot later.

### Reserved cow after Tanner removal

The complete Tanner13E0B0 AI2 contact branch establishes reciprocal
9F6 ID/9F8 global pairs, routes Tanner and cow to the Tanner home,
sets TannerAI3 and CowAI4, and trims the cow route via198620(2).
TannerAI3 uses188340 before switching to AI9; there is NO extra
Home-distance check in that transition. Normalizing movement at a
remote location is therefore not semantically neutral preparation:
Flags0 can satisfy arrival and advance the native Tanner job there.
TannerAI9 frame8 sets the selected CowAI6 (no HP/death-marker hit).

Cow158780 still checks its original farm lifetime, pause state and
nonzero farmer slot. In cow states4/5/6/110 it clears its original
farm animal slot when that slot still contains its own ID. This can
happen before Tanner removal; continuous animal-slot membership is
not a valid reservation requirement. A3A70 creates those cows in
slots1..3, records farm990/global9C0/slot9EE/employer9F0; slot0 is
the farmer. The animal birth relationship is distinct from the
Tanner reservation.

CowAI4 checks the Tanner global and Tanner8F8==0, NOT TannerLife2.
A marked Life3 Tanner can therefore still satisfy this check until
1869C0 clears its record. Cow4 may reach AI5 earlier in that same
unit pass, depending on ID order. If the global/marker check fails,
it stops, decrements the cow count and enters AI110. Cow5 does not
revalidate the Tanner: it increments920 and at1001 entersAI6, whose
animation then leads to110 and the ordinary33-update fade to Life3.
A cow already in5 is therefore allowed to use that native timeout
after the Tanner disappears. Cow9F6/9F8 need not become zero before
record deletion. Farm invalidation or other native retirement may
also mark it Life3. No universal immediate reservation-clear or
synchronous animal-slot release follows from deleting the Tanner.

### Ordinary hiring is player-ID based, including AI owners

Full CEF00 loops playerIDs1..8 without a human/AI ownership branch.
It excludes mode6; ordinary hiring is skipped in mode1. Each player's
Keep94 and KeepDoor1D4 must be positive, then vacancies68 and ready
peasants88 must be positive before B6890/C5990/B6340. B6890 accepts
live owner-matching buildings with vacancies, excludes building8/9,
refreshes access via C90E0 and requires the player's reachable PCL.
C5990 orders the candidates by332 and BFB50/B8DA0 priority. B6340
passes the same playerID to190B30. That allocator selects an existing
Life2/type1 Peasant with owner6EE==playerID and employer9F0==0;
it excludes AI4/5/109/106, sets target922/Home990/global9C0/access,
and starts AI109. B62D0 publishes employee ID/global/slot/employer.
Owner2 therefore uses the same ordinary hiring mechanics, provided
its actual Keep, door, peasant and reachable-workplace gates hold.
A prefab owner field alone does not establish those prerequisites.
This does not prove a particular AI strategy will create that world.

Reproduction: CURRENT-filtered complete function records for CDE60,
C60F0 (in particular its final four heartbeat clears), C9550/C98A0,
B6340/B62D0,14D6F0/14DAC0/193F10/19B930,196F80/196FD0/187200,
182B00,1377C0/A43C0/AD540,13E0B0/158780/A3A70 and
CEF00/B6890/C5990/190B30. Use tools/semantic/query.ps1 function RVA;
the database manifest and binary_hash must match CURRENT.json.
These contracts neither free all job-specific resources synchronously
nor authorize manually replaying work, modifying cargo or resuming
an old job after a removal marker.


## Free Peasant campfire movement and genuine accepted steps (27 November 2026) [Vanilla facts]

Canonical native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, freshly checked during the closed feature audit. Confidence: confirmed static control/data flow. Complete hash-filtered exports were inspected for D2C40,17FEF0,12A8F0,CE400,BBF20,BD5D0,199D50,182B00,1855A0,196280,187200,19BA40,19B1B0,196840,199CD0 and190B30; compact working exports are `peasant-next-<RVA>.c` under `.work/a/rescue-sp/001` (regenerate from the CURRENT-selected semantic dataset if absent).

- D2C40→17FEF0 produces real Peasant lifetimes. The native type1 handler12A8F0 sends free Peasants through AI0→CE400→AI7→AI8. CE400 validates the actual player's Campfire building (native type55 and owner), writes unit990/9C0, and derives destination992/994 through BBF20's24 stored places. For an ordinal above23, BBF20 uses unit9DC modulo24 as the substitute index; it does not simply reduce the ordinal modulo24.
- Only a different destination XY makes AI0 call196280(mode0) and select AI7; an already reached place selects AI8. AI7 refreshes the Campfire place, may republish after197020 detects a changed target, and enters AI8 after188340 reports arrival. BD5D0 is the distinct KeepDoor route. AI8 publishes no ordinary new movement order itself; animation completion plus Campfire-global/ordinal/PCL disagreement can return it to AI0.199D50 concerns AI111..116. This proves neither eternal idleness nor an ordinary building-free Campfire route.
- In182B00, the type-specific AI dispatch precedes generic1855A0. Generic movement handles real flags2/4 also for a Peasant in AI8; accepted Next73C/738/73A is published only when a step actually starts. The audited successful free-Peasant request through196280 publishes target744/746, positive754 and flags2 but does not by itself initialize accepted Next73C or change AI918. The failure path is separate:199CD0 can set AI110 for the audited wall-current/8FC0 case. A positive request or requested target alone is therefore not proof of an accepted physical step.
-187200 only performs the9B0 unhide branch and180230 call; it is not an independent AI/route writer.19BA40 performs its separately audited pose/occupancy normalization without restoring a job/cargo or choosing a new AI.190B30's employer9F0 and recruitment/transition exclusions remain independent constraints; a temporary Peasant type does not identify a free, unreserved civilian.

All numbers above are native RVAs or native unit-field offsets for this exact image, not offsets into the public biased GameUnit view. Test staging and the observed Campfire terrain qualification failure belong to the mod acceptance record, not to these Vanilla facts.

## Player recruitment command, rally flag storage and rally target, 12 December 2026 [Vanilla facts]

Canonical DLL SHA-256 freshly rechecked as
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Confidence:
confirmed static control/data flow from the CURRENT-selected function records and a
capstone read of `0x92860..0x92A20`; no runtime test is claimed by this section.

- Managed `MainViewModel.ButtonCreateTroop` (HUD command `ButtonCreateTroopCommand`)
  sends `GameAction(MakeTroop=1007, amount 1/5/1000 by Shift/Ctrl, chimp)`; the same
  command with a `MAPPER_PLACE_ASSEMBLY_POINT*` parameter only calls
  `EditorDirector.placeBuildingInteraction` (flag placement mode). Chore 31 handler
  `0x127A0` reads type byte and amount and calls `0xD5250(player, type, amount)`.
  `0xD5250` loops `0x190CA0` (European types, building argument player resources
  `+0x15C`), `0x1819D0` (types 70..76 with `+0x24C`, 78..85 with `+0x29C`, engineer/
  tunneler/monk variants) until one call returns 0. `0x190CA0` checks gold `+0x50C`
  and the per-type goods at `+0x4D0+good*4`, then takes the first living own type-1
  unit in ID order whose AI state is not 4/5/0x6A/0x6D; it does not require the
  building argument to be nonzero.
- Player resource record base for player p is `0x366C210+0x1343FC+(p-1)*0x583C`
  (equivalently `0x379ADD0+p*0x583C`); gold `+0x50C` and bows `+0x514` match the
  installed Extender `GamePlayerResources` fields.
- Chore 102 handler `0x19AF0` (signed category byte, short X, short Y; only when the
  movement-target mask `0x3A11EA4[y*800+x]` is set) stores rally flags as two signed
  shorts: European categories 0..6 at record `+0x22E0+c*4`, categories 10..16 at
  `+0x3950+(c-10)*4`, 20..24 at `+0x39A4+(c-20)*4`, 30..39 at `+0x39AC`, 40..49 at
  `+0x39B0`, 50..57 at `+0x3F04+(c-50)*4`. A click on the player's own building of
  the category's excluded types (8/9/0x38/0x39/0x3A/0x6C for European) clears it.
  `0xB8790` only draws these flags for the open panel.
- Placement `0x90CD0`: for the European flag mapper 332+c the click branch at
  `0x929D3` rejects (`JE 0x91FEB`) when the clicked tile is not reachable through
  `0xE2610`; the preview branch sets status 0x18000D instead of 0xD at `0x912A3`.
  The mercenary branch at `0x928E0` is the same test with category mapper-350.
- `0xBED20(manager, player, category, unit)` is the European rally target choice
  (callers include the type handlers `0x13F540`, `0x141DA0`, `0x143400`, `0x145030`,
  `0x146A70`, `0x1483F0`, `0x1493E0`). With a set flag it scans 49 spiral offsets
  (`0x2DD500`) around it from the player/category counter `0x379F5FC` and accepts the
  first tile that is unoccupied (or own) and has a reachable path component via
  `c_game_get_next_reachable_pcl_to_destination_for_player`; if none, it returns 0 and
  no rally target is written. Without a flag it uses 72 stored places when the
  building `+0x15C` exists. `0xBFD40` is the analogous single-flag choice at `+0x39AC`.

The mapping of `MAPPER_PLACE_ASSEMBLY_POINT1` (category 0) to the Archer is taken from
the barracks HUD layout (`HUD_Buildings.xaml`, button beside the Archer); the
category argument of each type handler's `0xBED20` call was not traced. The
UiAcceptance series `SP-pathfinding-rally-recruits` observes it at runtime.

## Local recruitment affordability before chore 31

Confirmed static, canonical FBCB9319 PE, 2026-12-25. The local MakeTroop
dispatchers call three predicates before sending the command. Each reads
the view player at 0x88E3D70, checks permissions and the population cap,
then compares the signed gold balance at 0x379B2DC + player * 0x583C.

* 0xD5B56 calls 0xD69A0. At 0xD6A09 ECX holds the European cost after the
  mode override, RDX is type minus 22 and R9 is the player byte offset.
  Failure jumps to 0xD6A7B. Success checks goods and horses, then peasants.
* 0xD5DF6 calls 0xD6A80. At 0xD6B00 EDX holds cost after the special type
  80 override, R8D holds type and RCX is the player byte offset. Success
  at 0xD6B0D needs two available peasants for type 83, otherwise one.
* 0xD62A6 calls 0xD6B40. At 0xD6B97 EAX holds the price from 0x311D18
  indexed by RCX = (type - 70) * 4. RDX is the player byte offset.
  Success at 0xD6BA4 checks peasants before the 0xD631A executor dry run.

These predicates return zero for insufficient gold without changing it.
The payer during subsequent execution of chore 31 comes from the command.

## Gold operands and HUD quantities

Confirmed static, FBCB9319 and Assembly-CSharp BC8B6A39, 2026-12-25.
The European executor keeps type in R9D, payer in EBP and resource offset in
R15 at 0x190D25. The gold price in R14D is zeroed for [0x8574B90] != 0 and
[0x87ECABC] == 0 (0x190CD9/0x190D0D, also 0xD69B9/0xD69C2). The comparison
at 0x190D30 and successful debit at 0x190F96 use the same R14D.
In the other executor EDI holds type, R14D payer, R15 payer offset.
0x181B75 compares [RCX+R15+0x379B2DC] to EBX. At 0x181B7D sufficient
gold branches to 0x181B88, otherwise reason 1 is stored at manager+0x650
before exiting through 0x181C06. Payment at 0x181DDB subtracts EBX.
Local support and tunneler dry runs call that executor at 0xD60C0 and
0xD688D. The comparisons at 0xD5D8A, 0xD5FD4, 0xD64C4 and 0xD6915
are on failure feedback paths after the admission or dry-run result.

Managed IL (Mono.Cecil on the installed assembly): FatControler.NoesisGUIUpdateChecksInGame
reads GameData.getChimpGoldCost 31 times, once for the hovered maximum
(positive price only) and 30 batch comparisons including the joint engineer
and ladder check. It refreshes ButtonEnterCreateTroop on hover. MainViewModel
uses one price read in setCreateTroopText and four direct reads for support
units in ButtonEnterCreateTroop. TroopCostText includes the selected quantity.

## AI raid membership during recruitment (2026-12-29)

Evidence for the SHA-256 above, canonical x64 disassembly and local controlled SP runs 497-500. All addresses are RVAs.

- The AI branch around 0x40C13 uses 0x292F0. It writes role 2 at manager-relative +0xA82 (GameUnit +0x426). The 28-row lookup at 0x2B780 can match the pending type as well as the current type. The path to 0x11D370 admits the slot to a harassment tribe before transformation finishes.
- Correction from controlled runs 506-509. At 0x1836B4 a zero selection flag (manager-relative +0x8FC, GameUnit +0x2A0) branches to 0x1839ED. This skips both strength accounting at 0x1836D3/0x1836E2 and role dispatch at 0x183780 (table 0x184EB4). A non-selectable trainee with role 2 does not increment the raid counter. For eligible role 2 the increment at 0x1837F1 targets 0x379DEBC + player * 0x583C. The recruiter checks it at 0x408E2 against 0x2CC10. No tribe ID or raid membership count enters that comparison.
- Tribe aggregation at 0x11A700 can include the member in totals and type comparisons even when 0x194AA0 returns zero for type 1. AI preselection at 0x11DD10 marks excluded members (+0x428), consumed on the AI path at 0x11B520. In command 9 dispatch at 0x11E960 the switches at 0x11FD01 and 0x120074 exclude type 1. Group membership alone does not establish a melee order.
- In the offline save fixture, calling 0x1819D0 then 0x292F0 gave tribe 4289/745808 a 54th member, unit 1139/922644, type 1, state 109, role 2 and pending Camel Lancer. In run 500 it was still transforming at tick 24165, transient at 24166 and a live Camel Lancer at 24167. The test supplied building candidates explicitly since the offline mode did not publish the regular list. This establishes the mechanism, not the recruitment state in the original player log.
- Controlled offline run 504 issued a successful replacement building attack during state 109. The 53 current riders moved (101), while the recruit remained in 109 and later stood in 105 after conversion with the same tribe and GlobalId. The original 53 were still moving towards building 197 at the later sample. This does not establish how long the converted rider would wait with normal periodic AI enabled.

### Active AI and the missing order (2026-12-29)

- 0x1819D0 calls 0x117000 to assign the recruit to a preliminary tribe. 0x11D370 increments the destination count, sets a membership bit, writes leader, group identity and ordinal, then updates the scan start via 0x11E820. It neither removes previous membership nor forwards a previous command. Blind repeated assignment inflates the count. 0x123EA0 decrements even for some stale references, so check the old bit and identity before removal. Removing the final member marks the old tribe for retirement.
- For slot 180 in 0x3E200's ordinary attack path, 0x2DC30 checks the percentages from 0x11A700, using the threshold 11. The first call checks +0x616 and +0x61A. With a matching live target the second check also considers +0x614. A positive result can preserve the current attack while a late member is idle. Membership alone provides no resumption deadline. The observed refresh of 100 at player +0x379E6DC is not a guaranteed 100-tick retry.
- Controlled active Saladin skirmish, 4spielerkarte.map, age relative to first hires. Three riders, a fourth hired and a successful command 9 issued at age 70. The test seeded the raid cooldown to 100. In 506 (normal membership) and 507 (role 2 immediately, classification delayed until conversion) the raid counter remained 3 through age 104 and became 4 at 105. At 100 the respective troop counts were 4 and 3. In both runs the fourth member first moved at 1951, when it was alone. This is a measured outcome, not a hardcoded delay.
- Integration experiment 508/509 additionally used the APIShared order ledger and internal single-member attack initializer at 105. Both recorded movement at 105 and attack state 107 at 1802. In 509 the sole trainee was explicitly removed from preliminary tribe 2 before admission to 4498. No production hooks changed.
- Exceptions to a generic delayed join include the moat-digger check at 0x4096A (slot 10 versus AIC +0x160) and the engineer check at 0x2EDC7 (slot 165 versus two members). Both read physical tribe size at manager-row +0x5C. Neither can be preserved by a role write alone. See also [AI military admission](AI_MILITARY_ADMISSION.md).

### Mixed cohorts and role 50 (2026-12-29)

Canonical FBCB9319 disassembly. 0x117000 uses player +0x225C (four WORD IDs)
and +0x2264 (four DWORD globals), or +0x38F8/+0x38FC for type 37. The
leader removal path at 0x123EA0 → 0x11A2B0 uses the indexed membership
bits via 0x119F90. For each eligible unit it writes GameUnit +0x2D2 without
checking that +0x2D4 and +0x2E0 still name that tribe. A stale bit from a
previous assignment can therefore affect the current leader of another group.

At 0xABD5B the building routine 0xABA20 loads 50. Its tile scan at
0xABD7E follows the unit chain through +0x8FA (unit manager row). For a
matching owner at +0x6EE it writes 50 to +0xA82 at 0xABDA8, with no check
for training state, selectability or prior military role. The other writers
0xAC0C8 and 0xACCE6 have different surrounding state changes. A value of
50 alone cannot establish that a unit was previously a raid recruit.

Controlled Saladin runs 511–513 with two outposts, three raid trainees,
one defender, one patrol member, one home digger and one shock recruit.
At age 25 the four reservations were each size one while the defender and
siege quotas were zero. At age 40 those quotas were two and one. In 512
the first three units kept their preliminary tribe 1/1011 and changed from
role 2 at age zero to 50 at 25 while still non-selectable in state 109.
They retained 50 through age 69. Moving the disposable peasants from
dy 4–24 to dy 42–68 in 513 preserved role 2. That is a position-dependent
reproduction, not an instruction trace proving which writer ran.

## Reload and physical checks (2026-12-29)

SP RaidJoinProbe 519, 520, 522 on this hash, 4spielerkarte.map, Saladin.
After the age 78 save and reload, unit 17/1018 retained role 2 and its old
tribe global ID (1042 for training, 1040 for an injected early admission)
but the tribe ID and leader became zero. State 109 and timer 9 at age 79.
519 without detached recovery reached raid quota 4 but tribe size 3.
520 with recovery also saved during life 4. At age 105 both counts
were 4 and the same converted camel executed state 101. 522 simulates
an old admission via native assignment before setting role 2.
This describes the observed load path, not every possible group.

Static cross-check in the canonical decompilation (lines 35293-35298
and 35589-35594): physical group comparisons can trigger 30310 and
303E0 (28945-28994). Those repair loops use live role membership
without the selection filter of the quota pass. Roles 6/7 therefore
cannot safely substitute a private pending count for a physical slot.

## Reservations across the load boundary (2026-12-29)

SP 535 and 537, same binary and RaidJoinProbe.raid-reservations,
save at age 10. At age 12 the trainees still had roles 1,4,5,18,6,
7,10,22,22,16,17,19,20 and old group globals but zero leader and
tribe ID. The former groups were None, global 0, count 0. The AI
storage globals still matched slots 1,170,10,189,166,167,18,165,
165,15,186,190,192 respectively. The defender, guard and engineers
were still detached at age 40. In run 540 the defender reused 4498
(former raid ID) with global 1038. Comparing only the numeric ID
would therefore misidentify the group. In 542 with slot recovery
all these reservations matched after load, three raid members joined
4490, defense/siege/guards/siege engineers were 2/6/2/1 at age 40.
In the genuine paired save/load 532 the pending AI camel was 3/1028
on both peers, tribe ID zero after load and across resync at 608.
These tests do not establish that every save clears every group.

SP 536 also observed a peasant in state 109 with role 17 and target
WOODCUTTER, not a soldier. Qualification needs the target type.

## Civilian roles after interrupted recruitment (2026-12-29)

Vanilla FBCB9319. RVAs below. Distinguish the role word (unit +0x426,
manager +0xA82, stride 0x490), selection (manager +0x8FC), training
and physical group membership.

* 0x182B00 at 0x1836B4 skips to 0x1839ED on zero selection, before
  the role pass at 0x183780. A normal woodcutter with role 17 adds
  neither cover (0x379D994) nor siege (0x379DEC0). See 0x2CE40
  (cover quota) and 0x2FD40 (cover sizing). Likewise roles 6/7
  (0x379E70C/0x379E714, buyers 0x40430/0x40230) and 2 (0x379DEBC).
  These are per-owner counters at stride 0x583C. No type whitelist
  is implied by this gate. 0x19A240 resets selection. In the dispatch
  table at 0x321CB0 neither peasant nor handlers of worker types
  3,4,6-8,10-21,31-34,36,53 set selection. The monk is a military unit.
* 0x12A8F0 advances peasant training in state 109 and credits
  0x379E6D4 only for qualifying military targets with the pending
  marker (+0x9CA) and positive phase. See cap readers 0xD5B40,
  0xD5DE0, 0xD6030, 0xD6290, 0xD6830, 0xD69A0, 0xD6A80, 0xD6B40.
  State 101 instead follows a path via 0x188340 and can resume.
  A worker target in 109 does not count towards this military sum.
* 0x1819D0 commits target (+0x922), state (+0x918), marker and
  payment (Arab bow 75, debit 0x181DDB). 0x294B0 assigns a siege
  role and resolves the group via 0x2B8D0 for 0x11D370. The group
  movement path 0x11B520 can write state 101 at 0x11BF90 to a live
  unselectable peasant in state 109. The old target can survive.
  0x190B30 excludes states 4/5/109/106 but accepts 101 without
  checking military target, role or group. Job allocation via
  0xB6340, 0x190B30 and 0xB62D0 can overwrite the target without
  refund or clearing role/group. Military hires 0x1819D0 and
  0x190CA0 also allow 101. State 101 alone is no proof of a hire.
* 0x117520 / 0x11A700 can detach workers via 0x123EA0 on staggered
  group maintenance. 0x194AA0 explicitly spares the peasant, then
  uses the table at 0x3223D0 (includes the worker types above).
  Physical size can include a worker until cleanup. Detachment
  leaves the role. 0x3D840 and 0x3E070 require valid group identity
  and physical size below selected count minus 1 (role 7) or minus
  5 (role 6). 0x30310 and 0x303E0 then transfer live same-owner
  matching roles from outside the destination via 0x123EA0 and
  0x11D370 without checking type, pending target or selection.
  Physical size can thus also mask a deficit. An analogous role-17
  worker refill was not established. 0x2A6B0, 0x2B5F0 and 0x3FE50
  check machine types when testing the role-21 exception.
* 0x190B30 sets +0x9CA to 1 too. Never classify by this marker
  alone. The role-2 checks in 0xBA940/0xBE6D0/0xBED20 are reached
  by military handlers. 0xA65A0 and 0xA8E40 inspect the first
  crewman's role 22 to tag a new machine 21, not all workers.

Corroboration, automated SP with APIShared active, 4spielerkarte.map.
In stress run 547 the Sultan's 461/7934 was observed at relative tick
3782 as a peasant targeting Arab bow, role 17, state 101, group 4433.
At 3874 the target was woodcutter in 109. At 3908 the worker still
belonged to 4433, at 3931 group zero, at 7133 a peasant again with
role 17. This trace alone cannot identify the original order issuer.
Controlled SP 548 used native paid hires and group orders. Three of
14 bows (roles 17/6/7) changed from 109 to 101 on MoveTo at age 3.
Timers stayed 3 at age 40. Native worker hire at age 42 reused these
three IDs. At age 80 all three were woodcutters with selection zero,
two still physically grouped. At 200 all were detached. Siege 11,
cover and both guard counts zero at 40, 80 and 200.

Controlled SP 549 repeated 548. The training count went from 14
at age 1 to 11 at age 4 after the moves. At 111 we deliberately
retagged ten selectable soldiers as seven economy protectors and
three bodyguards outside their target groups. At 113 we resolved
empty valid slots 166/167 and invoked 0x3E070 and 0x3D840. Actual
group sizes became 8 and 4 including woodcutters 2/1006 and 3/1007.
An explicit MoveTo changed each worker from 9 to 101. At 114 both
were at state 0, consistent with the unknown-state fallback in
0x12BC00. At 150 both were detached in state 1. Guard counts stayed
7/3. No sustained lockup or production loss established. The deficit
and the subsequent movement order were controlled inputs.

### Order and buyer boundaries

FBCB9319. The European and gold paths both initialize +0x918 as
a dword (109 with zero resume), +0x986 as 0x0100 (forward phase),
+0x9CA as 1, +0x920 as 0 and +0x922 as the pending type. The worker
buyer at 0x190B30 uses the same forward direction. Its fifth parameter
is a job index. The SE transition notification (BulkUnitDetours,
worker transition hook 3) is inside the function after selection.
It cannot keep an interrupted peasant out of that selection.

At 0x11B520 the 0x196280 member call can be followed by a fallback
route and a state 122 write on a failed path. 0x11D6A0 can write
120 after 0x197050. 0x11E960 includes 101 and 103. 0x122B40 also
contains those states but tests +0xA9E first (type table 0x3226B0
is zero for peasant). Its failed route can mark a unit for deletion.
These are potential order states, not proof every dispatch reaches
a peasant. In 0x12A8F0 a state-zero restart with the marker changes
+0x986 to 0xFF20 and resume to 4. A reverse transition must not be
treated as a paid forward hire. In 0x186D10 a forward transition
to type 1 is a return to peasant, not military training.

## Dynamic economy protection demand 2026-12-30

Confirmed by disassembly of the current native image. In 0x2AE40 the
comparison at 0x2AE93 gates a player by [0x382D078]. After the peace
checks, 0x2AEB2, 0x2AEBC and 0x2AEC6 call economy protection 0x40430,
bodyguard 0x40230 and normal recruitment 0x40740 in that order.
The first call uses the profile root in RCX and the owner in EDX.
0x40453 reads the one-based profile index from player +0x2300
(base 0x379ADD0, stride 0x583C). A zero index skips the call body.
0x40468..0x4047A read the signed base from profile +0x150 at stride
0x5E4 and skip negative bases. A base of zero can still produce demand.

0x40480..0x40497 compare the active role 6 count (+0x393C) with
base + trunc_toward_zero(signed player[+0x3940] / 2). At or above
that total the buyer exits. Below it, other prerequisites still apply.
0xCABA6 increments the dynamic input and writes the required position
at +0x3934/+0x3938. 0x3E0A1..0x3E0D4 decrement positive values and
cap the result at 50. Neither the saved base nor a single snapshot
of the dynamic input is sufficient to reconstruct a later purchase.

## Player recruitment clock 2026-12-30

Confirmed for the native instruction paths. The selector 0x382D078
is manager 0x366C210 +0x1C0E68. It is not elapsed map ticks modulo
50. Before the call at 0xD1DDA, 0xD1D4F increments a separate field
at manager +0x3A3818 and wraps it at 200. 0xD1DC8 passes that field
in R8D to 0xCE330, which increments the selector and zeroes it at
0xCE381 when the input is divisible by 50. 0xCF8F6 and 0xCFB63 zero
the separate field. The copy at 0xD4875 writes the selector from
0x386EF24. The 0x2AE93 player comparison uses equality. A selector
above eight cannot select an owner in that pass. 0x57506..0x57554
also read this selector outside the three recruitment calls.
Changing it would affect more than military recruitment.

## Three player selectors and calendar phase 2026-12-30

Confirmed by disassembly of FBCB9319. Manager 0x366C210 +0x3A3818
(RVA 0x3A0FA28) is a phase in [0,199] in normal play. 0xD1AD0
uses the old value modulo ten for 0x616B0 and branches on the old
phase before the Extender tick site, including hostile-list rebuilds
at 0x181340. 0xD1D4F increments and wraps at 200. 0xD1DC8 passes
the new value and its zero test to 0xCE330 outside modes 1 and 6.

0xCE330 increments three dwords at 0x382D078, 0x382D07C and 0x382D080.
The first resets when the new phase is divisible by 50. Subject to
calendar gates 0xCE388 and 0xCE391, phase zero resets the second
at 0xCE3B6 and advances the week. Each fourth week resets the third
at 0xCE3DD and advances the month. These counters are not universal
phase encodings. 0xD09A2 and the conditional path at 0xD3D62 store
100 in all three. 0xD4875..0xD488D copy the selector triplet, while
0xCF8F6 and 0xCFB63 separately initialize the phase to zero.
Archived section 1023, byte offset 261880, contains little-endian
triples (37,287,287) at map tick 188, (1,151,451) at 352,
(15,15,215) at 13016 and (21,71,271) at 13072. In particular,
clamping or taking the remainder of the weekly selector is unsafe.

Direct dispatch from 0x2AE40 requires the appropriate owner and
other prerequisites. This is eligibility to run, not a guarantee of
a purchase, construction or order.

* 0x2AE93 uses the first selector. Peace-gated calls at 0x2AEB2
  through 0x2AEEE target 0x40430, 0x40230, 0x40740, 0x2ECD0,
  0x29520, 0x29B40 and 0x40620. Market 0x3F270 and raid 0x3E200
  follow outside that peace check. Value ten drives 0x30B10.
  0x57538 uses the same selector for AIV work 0x539B0 and
  shortage probes 0x2AA20.
* 0x2AF07 uses the second. Peace gates 0x2EAC0. The remaining
  calls include 0x2FE20, 0x3C2E0, 0x2FA30, 0x2A420 and, if the
  monthly selector differs, 0x2F080 with the third argument zero.
  Six positive countdowns are decremented here.
* 0x2AFD8 uses the third. The branch calls 0x61860, 0x3E070,
  0x3D840, 0x2F080 with the third argument one, and 0x2F670.
  Thus restoring just the first selector cannot restore the other
  phases or the dispatches before 0xD1D4F.

## Peasant readiness for the role 6 buyer (2026-12-30)

Confirmed by disassembly of FBCB9319 and the 0x12A8F0 semantic export.
Peasant state 5 at 0x12ABC0 increments player +0x90 at 0x12ABE3.
0x12AC02 reads the animation timer (unit-manager indexed +0x908,
unit record +0x2AC). The signed byte table at 0x32D1B0 first reaches
zero at index 51. A nonpositive entry clears the timer and returns the
unit to state 0. For a positive entry the separate shared animation flag
at 0x9302CC is checked at 0x12ACA3 and can also cause that transition.
A tick-boundary sample of this shared flag is not an individual unit's flag.
State 0 increments ready count +0x88 at 0x12A99E. States 7 and 8 increment
player +0x2B6C at 0x12B137 and 0x12B25E. The latter counter is checked
separately from role demand by the 0x40430 buyer, called at 0x2AEB2.
0x4049D/0x404A6 exits on a nonpositive count before the 0x1819D0
recruitment call at 0x40552. Thus a state-5 Peasant is not evidence that
the buyer could place an order on this pass.

### Initial animation timer of a newly arriving Peasant

On the same native image, the spawn path at 0x1800D2 copies the
current signed RNG word (RVA 0x856A6D2) to indexed unit +0x9DC
at 0x1800D9 and advances the stream via 0x7530 at 0x1800E1.
The population arrival path at 0xD2E43/0xD2E4B/0xD2E5E uses the
low four bits as the initial animation timer at indexed +0x908.
This is before later animation updates, so the first sample after
an update need not lie within 0..15. The state 4 arrival path clears
the timer when entering state 5. Different times of arrival in state
5 can thus shift readiness even with identical state 5 durations.
This does not identify which earlier operation advanced the stream.

### Multiplayer load and the Peasant animation stream [Vanilla facts]

FBCB9319, Assembly-CSharp SHA256 BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789.
In Platform_Multiplayer.StartSave the managed map load at IL_021D
precedes the host's StartMultiplayerGame(true) at IL_046D/046E.
The client uses SetMPRandSeed(randSeedReceived) at IL_0594/0599.
For a fresh StartGame the host argument at IL_057E/057F is false.

In the native 0x94350 path the write at 0x94682 supplies 123456
to context 0x856A6D0 +4. The comparison at 0x95131 selects 0x8690
for mode 99, otherwise 0x9514D/0x95157 supplies 123456 and calls
0x8600 again. DLL_StartMultiplayerGame (0x87880) with a true
argument skips 0x7DD0 but **still calls 0x8600** and returns
the seed. DLL_SetMPRandSeed at 0x87440 writes the received seed and
jumps to 0x8600. These calls do not resume a saved draw position.

0x8600 clears both DWORD cursors at +0x9C48 and +0x9C4C, fills
20000 WORDs at +8 via 0x1DECF4 and primes both streams with word
zero and cursor one. For seed 123456 the first two words are 9977
and 22818. 0x7530 updates +2 using the first cursor, 0x7560
updates +0 using the second. They share the table. Restoring just
a cursor cannot reproduce a different seed's table. This trace
does not establish which consumers of the second stream affect
simulation, or that every SP or resync path follows this sequence.

### Multiplayer seed delivery and unit creation draws [Vanilla facts]

In the same managed image the host calls EditorDirector.postLoading at
StartSave IL_04C8. The client calls it either at IL_05C3 after the
SetMPRandSeed at IL_0599, or in processMessage IL_0130 after IL_011E
when the map is already loaded. Returning from StartSave alone does
not imply that the client has received its final seed. In 0xCDFC0 the
pair of calls at 0xCE02A and 0xCE036 advances the primary and secondary
cursors respectively before the observed first map tick on this path.

In 0x17FEF0 the call at 0x180000 enters 0x19A240. The conditional
0x19A47C call to 0x1909A0 leads to a direct 0x7530 call at 0x190AE8
and a tail jump to 0x7530 at 0x190B26. Thus the second draw returns
to 0x19A481, which is not itself a direct call site for the RNG.
The subsequent 0x1800E1 draw returns to 0x1800E6. The observed triplet
190AED / 19A481 / 1800E6 therefore identifies this unit initialization
path. It does not by itself identify a particular unit type.

For deer, 0x124F87 sets type 0x2C and 0x124F92 supplies 100 to
0x118130. See also HUNTER_PREY_RULES.md. 0x118184 skips growth
in flight. 0x1181FB increments raw herd WORD +0x600. 0x118209 and
0x118210 select the interval divided by four for count <= +0x5FC,
the full interval otherwise. 0x11821E resets the counter at threshold.
Growth is capped at +0x5FE. The masked word at 0x1181AD/0x1181C1
is sampled without advancing the simulation cursor. For deer below
+0x5FC the lower acceptance threshold is 25 instead of 100
(0x118246..0x11825A). The creation call at 0x118285 then enters
0x17FEF0. Separately, a draw returning to 0x1630E6 is the
0x1630E1 call inside the chicken update (0x162CB0), not herd growth.

## Civilian hiring during native repair (FBCB9319, 2027-01-01)

0xCEF00 has two direct callers. The regular scheduler compares phase to
0x5F at 0xD1C17 and calls at 0xD1C1F. Phase-zero transfer independently
calls at 0x15548 after its full sector sweep. For each eligible player
0xCEF67 calls 0xB6890, then the positive demand branch at 0xCEF6C
calls 0xC5990 and at 0xCEF8C calls 0xB6340. The latter is the direct
caller of 0x190B30. Its writes include target +0x922 at 0x190C58 and
state +0x918 at 0x190C76 (0x6D). This is a new work assignment. Do not
infer a paid recruit from state 109 or undo only the two unit fields.

Paired 646 (queue 734), AcrossTheStream, two human and six AI players,
load tick 340. At repair start and completion within tick 432, both
machines observed slot 124, global ID 11395, owner 3, (622,350), type 1,
target type 0 to 3 (woodcutter) and state 8 to 109. The controlled
client changes affected a different lord's HP and sector danger, never
this worker. RNG cursor 1795 and word 29289 stayed fixed, as did eight
sector fields across 6400 cells after repair. First sector differences
at tick 518 and first simulation cursor difference at 629. The worker was absent from the active-slot sample at 466, consistent
with a transient AliveState 4.
At 467 the same ID was observed as type 3. Missing from this sample
does not by itself prove death or a free slot.
