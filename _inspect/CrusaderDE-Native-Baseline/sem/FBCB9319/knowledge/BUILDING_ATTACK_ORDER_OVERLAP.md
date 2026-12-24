# Building attack order overlap and bounded wall early exit [Scope: Vanilla]

Static audit, 2026-12-13. Installed canonical CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT and the selected semantic dataset. Addresses are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed predicates, table targets, immediate writes, ordering and checked/ignored returns. No native function, game test or runtime hook was executed.

## Evidence and bounds

Primary Binary Ninja evidence: [building-attack-order-overlap-evidence.json](../binja/building-attack-order-overlap-evidence.json), containing ten function-info/decompile/disassembly captures (main dispatcher paginated), relevant raw code/tables, and successful closure of this task's own unmodified item19/view37. Other chats' views were not modified or closed. Independent PE/table/instruction checks: [building-attack-order-overlap-crosscheck.json](../binja/building-attack-order-overlap-crosscheck.json).

Existing context: [UNIT_COMMAND_PROBE_SCRATCH.md](UNIT_COMMAND_PROBE_SCRATCH.md#2026-12-12-building-and-wall-attack-loops-and-command-36), [APPROACH_LIST_BOUNDS.md](APPROACH_LIST_BOUNDS.md), [GROUND_ROUTE_BUILDERS.md](GROUND_ROUTE_BUILDERS.md), [MOVE_COMMAND_RELEASE.md](MOVE_COMMAND_RELEASE.md), [PLAYER_ATTACK_COMMAND_TRANSPORT.md](PLAYER_ATTACK_COMMAND_TRANSPORT.md). This closes the immediate dispatcher-overlap question previously left as a static candidate. It does not claim that a normal cursor gesture always admits the mixed selection/target, that an approach list is always nonempty, that a later attack fires or deals damage, or that a user-visible defect has been reproduced.

Raw unit offsets below use unitManager `0x67E8400 + id*0x490`; public view bias is `+0x65C`. Raw building offsets use buildingManager `0x64CCBB0 + id*0x32C`. Numeric type values and write contracts are primary evidence; SDK names are vocabulary, not a new compiled-assembly layout claim.

## Both loops admit the same ordinary ranged member

The building-command family is command9,36,38 inside `0x11E960`. Before its first loop, it records the building ID/global snapshot in tribe `+0x64C/+0x650` and clears patrol `+0x582`.

Loop1 admission at `0x11FC8F..0x11FCC3` and loop2 admission at `0x120009..0x12003D` independently require:

- WORD unit `+0x6E4 == 2`;
- WORD death marker `+0x8F8 == 0`;
- BYTE `+0xA6B == 0`;
- WORD `+0x8F6 != 1`.

Loop1 then clears DWORD `+0x748`. For ordinary ranged types22,23,70,72,76,81 the first type table targets `0x11FD47`; type74 increments its separate count before joining that branch. With command36 and building type `0x2D..0x30` or `0x4A..0x4E`, the building table directs these members to `0x11FD8A`, the direct-fire context writer.

The second type table directs these seven ranged types to `0x12009E`. That branch checks only command==36 before `0x1201F4`; **there is no second building-type predicate** distinguishing those gate/tower direct-fire cases. No prior-order, previous-loop marker or AI-state exclusion is added there.

The first loop's writes and its `0x197950` call do not change the four repeated admission fields. `0x119F90` reads membership in ascending set-bit order and does not remove a member after its first-loop visit. The intervening `0xDA020`/`0x123090` chain prepares, scores and compacts shared approach/search scratch; it does not mark the ranged member as consumed or remove it from this repeated member enumeration. Existing approach-list/callee contracts remain authoritative rather than assuming a fresh nonempty list.

## First-pass direct-fire writes

At `0x11FD8A..0x11FE6E`, for the eligible ranged gate/tower case:

| Unit field | First-pass write |
|---|---|
| WORD `+0x918` (AI) | 105 becomes101; other preexisting values are not changed by this comparison. |
| WORDs `+0x716/+0x718/+0x71A` | Building-derived aim X/Y/height. |
| WORD `+0x99C` | -1 (coordinate-target sentinel). |
| WORD `+0x98E` | Building ID. |
| DWORD `+0x9F8` | Supplied target identity. |
| BYTE `+0xA1D`, WORD `+0x9F4` | Both9. |
| BYTE `+0xA50` | 0. |
| WORD `+0xA30` | 10, after route clear. |

`0x197950` is exactly36 bytes and writes only DWORD `+0x752 = 0` (cursor/length pair), WORD `+0x92A = 0`, WORD portal `+0x8EC = 0`. It does **not** clear path flags `+0x74E`, AI, the four eligibility fields, `+0x9F4` or `+0xA1D`. Calling it a complete idle/order reset would be too strong.

## When the second pass actually happens

Loop1 must leave a nonzero requested approach count. A plain ranged member directly ordered against these buildings does not by itself establish that count; qualifying melee members can supply it. The native mode/tower restriction at `0x11FEE3` must also allow continuation. `0xDA020` and `0x123090` must leave a nonzero first candidate at image `0x60C89A8`, and the member must find a nonzero approach entry when reached.

Candidate rows are triples (approach tile, attack-context tile, score), based at image `0x60C89A4`; the second-pass pointer R15 initially addresses the second DWORD. `0x1201F4` reads approach `[R15-4]`; zero skips that member and leaves the pointer unchanged. Successful consumption advances R15 by12 bytes only at `0x120340`.

A bounded witness is a qualifying ranged member ordered before a qualifying melee member by native membership order, command36, valid gate/tower target, allowed mode and at least one prepared approach row. Alternatively enough rows must remain when a later ranged member is reached. This is a conditional native-state contract; the audit does not assert that every current UI selection can emit that exact order or that this witness occurred in a game.

## Second-pass writes replace the active movement/order fields

For a ranged member, the Ram-only branch at `0x1200A8` is bypassed. With nonzero approach, the ordinary path `0x1201F4..0x120340` performs:

1. WORD `+0x9F4 = 0` at `0x120223`.
2. Marker WORDs `+0x934/+0x936 = approach X/Y`.
3. If previous AI==106, WORD `+0x92A = -4 * WORD(+0x9A4)`; then AI WORD `+0x918 = 101`.
4. Native group-mode setup through `0x117820`, then `0x196280(unitManager,id,approachX,approachY,0)` at `0x1202B9`.
5. **No test of its return**: the next instruction compares unit type, not EAX. Afterwards WORD `+0x99E = 0`; context DWORD `+0xA00` and WORDs `+0xA40/+0xA42` receive the row's attack-context tile/X/Y; the approach pointer advances.

Consequently the first-pass WORD `+0x9F4 = 9` does not remain9 for this consumed member. The building ID `+0x98E`, target identity `+0x9F8`, aim words, `+0x99C=-1`, BYTE `+0xA1D=9` and `+0xA30=10` are not cleared by these second-pass stores. **Those retained fields alone do not prove that the original direct-fire order remains active or is queued for later.** The current order WORD has been zeroed and movement/context fields changed. Later unit-state firing, target reacquisition and damage are outside this immediate post-dispatch contract.

## Movement success and failure do not restore order9

`0x196280` (1293-byte body) has materially different exits:

- Invalid destination bounds/availability can return0 before current-position normalization and requested-target writes. The caller's earlier order/marker/AI writes still stand.
- After valid input it invokes `0x19B1B0`, which reconciles tile/fine/current/Next coordinates and presentation when current tile disagrees. This is positional normalization, not restoration of the building order.
- Valid-target processing writes requested `+0x744/+0x746`, clears portal `+0x8EC` and `+0xA4C` before later route admission/search can fail.
- If chosen start already equals destination, it returns1 with zero cursor/length, path flags0 and the appropriate endpoint/start fields. A successful nonempty route returns1 with route length, flags2 and cursor0, plus endpoints/start and moat state.
- Region/portal or builder failure can return0 after clearing `+0x92A` and calling `0x199CD0`. That115-byte helper can set AI110 (and BYTE `+0x986=0`) when native `+0x8FC==0`, type is not55/56/57, the current tile has wall bit `0x100`, and `0xE9D90` succeeds. Otherwise the caller's prior AI101 is not changed by that helper.

The ordinary building caller does not branch on any of these results and still publishes the row's context/consumes it. A failure is therefore not a rollback to first-pass order9. Conversely a retained context or dispatcher success is not proof of a usable movement route or successful attack. The already audited route-builder, portals and later movement consumers retain their own contracts.

## Ram special return is different

The same second-pass code has a Ram-only alternative through `0xDECE0`. Its separate `0x196280` call at `0x120130` **does test EAX**. Success performs its post-call marker/AI/context writes and skips the ordinary candidate row. A zero helper result or failed special movement falls through to the ordinary `0x1201F4` row path. This checked special branch must not be used to claim that the ranged ordinary call also checks its movement result.

## Nearby wall early exit, 0x12055F

The wall-command family (23/35/37) has its own first member pass beginning `0x120370`; it is not the building loop2 above. Its repeated life/death/climb/state admission clears `+0x748` for an admitted member, then uses its separate type table.

For supported siege engine types39,40,41,61,77, `0x198780` is called at `0x120483`. Its complete body computes required crew minus present crew for supported types; a nonzero result skips this direct order. With a zero result and command!=37, `0x120496..0x120508` writes target-reference/context fields `+0x98E/+0x9F8`, target coordinates, BYTE `+0xA1D=23`, WORD `+0x9F4=23`, calls `0x197950` and writes `+0xA30=10`. It does not increment the ordinary approach-count accumulator R13.

After the first pass, nonzero native mode `0x8574B90` together with nonzero `0x37ED4C4` replaces the effective approach count by the separately accumulated qualifying-Ram count (stack local `+0x5C`, initially0). Otherwise the ordinary count remains. At `0x12055C` the effective R13 is tested; `0x12055F JE 0x121B20` reaches the common **return1** epilogue when zero. This is before subsequent candidate preparation. An admitted fully crewed siege-only group can therefore receive direct wall order23 and return dispatcher success without entering later approach generation; return1 does not mean that an approach row was produced or every member moved.

`0x181E30` is called only later at `0x1207BE`, after this zero-count exit, in the wall family's second-pass special siege branch; `0x198780` is checked again there at `0x1207A9`. It searches eligible neighbouring placement tiles using player/PCL and footprint checks. That branch tests `0x196280` at `0x1207FA` only for an additional `0x11C650` call; it then continues its own wall-context writes. These wall helpers do not participate in the ordinary ranged building-overlap branch. No complete wall attack trajectory/damage claim is added.

## Result and remaining boundary

The earlier double-admission candidate is now a confirmed conditional **write-order overlap**: eligible ranged members can receive first-pass direct-fire context and then second-pass approach/context writes, with different checked-return behavior between ordinary and Ram paths. This is not a reproduced gameplay bug or a recommendation to suppress either loop. Remaining questions are actual UI/mixed-selection reachability, later unit-state consequences and observed gameplay impact, which need separately bounded evidence; runtime acceptance remains unperformed.
