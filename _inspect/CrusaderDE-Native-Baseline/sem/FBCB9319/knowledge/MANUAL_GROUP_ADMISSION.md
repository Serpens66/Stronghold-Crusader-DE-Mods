# Dry mixed-group admission before order mutation [Scope: Vanilla + mod integration]

Observed 2026-10-26; installed native SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Confirmed-static control/data flow; game command latency and real multiplayer
acceptance are separate, pending measurements. Replaces the Post-only repair in
[MANUAL_GROUP_REGION_RECOVERY.md](MANUAL_GROUP_REGION_RECOVERY.md).

## Closed native chain and mutation boundary

Input 195E30 stages the Chore before feedback. Player wrapper 196100 updates tribe
record +56C before invoking group dispatcher 11B520. Group records use stride 688,
leader +5A and count +5C; unit IDs remain one-based. The ordinary group's DA590 /
D9C40 / DAFD0 membership search can continue looking for disconnected members.
Use its existing 117BC0 / E7C40 branch to enter 118E00 early for a supported split
group: return the real leader from 117BC0, then zero from the matching group-only
E7C40 call without running that flood. The immediate zero branch calls 118E00;
no E7C40 flood output is consumed before this call.

118E00's whole 497-byte body SHA-256 is
`FE838B2718364376F36321E32940F4418AF6678151501D17A74E0F4B0E897A39`.
Its native alive/kill/state/ownership/mobility predicates precede 118F50. At 118F50
the first per-member order store writes target X to unit-manager + id*490 +934;
the following instructions overwrite AI state, movement state and target Y before
196280. That terminal function additionally writes requested target and can clear
the 1000-byte packed route before returning failure. A terminal move loop or a
post-return-only veto cannot preserve an old moving order.

Gate span [118F50,118F5E) is exactly two instructions (9 + 5 bytes):
`664689BC2934090000 BA65000000`. Resume is 118F5E; rejection continues at 118FBE.
Full native executable-section direct-edge scan found no incoming edges into the
span. 118E00 has no indirect jump table or alternate entry in this block. EAX is
unit ID, RCX=id*490, R13=unit manager, RSI=tribe, R15W=target X. The native gate
saves/restores R10/R11, flags and stack; no managed callback or allocation occurs.
Windows x64 NT_TIB.Self (GS:30) binds its active state to the executing thread.
Unit global identity is native +6F0: GameUnit starts at +65C and GlobalId is +94.

The full unit copy starting at +658 is not the GameUnit view base. In particular,
native +A9E is GameUnit +442 (N000000DB), not +446. The writer at 19A44C in 19A240
loads it from type table 3226B0[type*4]. Stationary Trebuchet/Mangonel/Ballista have
zero there; Spearman, Slave, Catapult and Fire Ballista have one. Keep the complete
native common predicates; the additional filter only excludes, never grants.

118E00 clears native +748 (GameUnit EC/EE) and +74C (GameUnit F0) before 196280.
It does NOT clear PathPlanStateBitFlags: the installed Extender layout puts those
at GameUnit F2 (native74E), MovementSubstep at F4 (native750). The checks at 196305
and 19630F select current position only when flags==0 AND substep==8; otherwise
NextTilePosition2. The existing GetNativeMovementStart helper matches these checks.
An initial draft incorrectly associated the +748 store with the flags; installed
Marshal.OffsetOf results and full disassembly disproved that association before
build. Regression coverage includes flags!=0 with substep8.

The preceding 19B1B0 normalizer derives current coordinates from packed current
tile ID. If they differ it rewrites both current and next coordinates and enters
18BE50. Such incoherent records remain unsupported by the filter; it neither
executes normalization as a probe nor predicts the post-normalization route.

## Region proof and integration [mod integration]

E2610(player, source, destination, signed native mode) has no tile path search.
Its complete body/write contract remains in UNIT_COMMAND_PROBE_SCRATCH.md:
manager+98/C0/C4 (three int32) restore in finally for query-only use. Equal positive
regions avoid a query; other answers are reused only for a single command and key.
A positive macro answer is not a proof of a tile route or movement permission.

The new batch is prepared before queue and formation mutation. Ordinary groups
with unsupported moat, Assassin, structure/exit or active-provider contexts keep
existing routing. Shift insertion is identified by a read-only queue predicate;
admission runs when its waypoint executes. All-excluded commands skip 11B520 and
never open queue/formation completion scopes. Player-wrapper +56C is restored for
that rejected invocation, with nested frame ownership preventing parent rollback.
Mixed groups enter 118E00 once and the native stamped exclusion table skips writes
to excluded identities. Topology invalidation disables the current mask; stale
parents cannot reactivate it on nested return. No tribe membership is rewritten.

Formation protocol 7 retains full ordered selection identity with a separate hash.
Canonical execution filters members before slot generation, preserving direction,
density and intended width. Its execution plan hash includes the selected identity
and admitted subset. A filtered plan is generated in synchronized simulation;
the sender's full-selection preview plan cannot authorize it. Missing preview
slots do not block native dispatch. Observed rejection/partial execution consumes
the input once instead of replaying the entire group. Multiplayer acceptance
requires matching builds on both peers; mixed protocol builds are not validated.

Production-source fixtures exercise actual admission, formation and dispatch code.
The real generated X64InlineHook is executed against destructive order/path writes,
checking unchanged old state for exclusions, thread/tribe/generation/global-ID
guards, ABI/flags, and 100/200/550/1000 members. Harness timings exclude the engine
and real E2610 and must not be reported as in-game command latency.

## Admission flood and member check 0x124740 (audit 30.10.2026)

Source: pseudocode of `0x11B520`, `0x124740`, `0x119F90` in the semantic export and the disassembly of the installed DLL (FBCB9319).

- `0x11B520` floods from the leader tile with the group's mode (`0xD9C40` Assassin, `0xDAFD0` moat, otherwise `0xDA590` without target) and budget `d*d/2` from `0x79C0` (`d` above 0x2D), then calls `0x124740(tribeManager, tribe, generation 0x60AD664)`. While it returns 0 the whole flood runs again with budget +5,000 (capped at `0x4E520`), each time followed by `0x124740`.
- `0x124740` (body 0xAC bytes, SHA-256 `FFB294BD9F96BE36B85A9D7D3031746B843F7D1D1F98148E169003E449C9817C`): `count` = signed word at tribe `+0x5C` (stride `0x688`); for `i` in `0..count-1` the member `u = 0x119F90(manager, tribe, i)`; it returns 0 at the first `u` with word `[0x67E8AE4 + u*0x490] == 2`, word `[0x67E8CF8 + u*0x490] == 0` and signed stamp `0x52C2550[int [0x67E8B2C + u*0x490]] != generation`; otherwise 1.
- `0x119F90` (body 0x8C bytes, SHA-256 `CD5DAE0B455BA6CBFC20D0193849591A8250C710C8B77BBDCFFF6908FBD1544F`): 0 unless tribe word `+0x40 == 2` and `0 <= i < count`; otherwise the bit position of the `i`-th set bit in 625 words from `+0x60` (bits 0..15 each, `word*16 + bit`), scanning from the first word, and 0 when there are fewer set bits.
- So one `0x124740` call costs O(count x bit positions); `pf-flood-1` (`test_stresstest4.sav`): 96-221 calls per second, about 9 ms of simulation time per second, at most 2.4 ms per call.

## One-pass member check in BugfixesAndQoL [mod integration]

- `BugfixesAndQoL/src/UnitCommands/Native/TribeFloodMembership.cs` answers `0x124740` in one pass over the bitset with the same member order, the same unit-slot-0 cases and the same first failing member. It is used only when both bodies above match (`UnitCommandPathRuntime.exactFloodMembership`); BugfixesAndQoL's flood hook keeps its own bypass rule on top. DEVDIAG compares every call with Vanilla's original: 0 differences in `pf-flood-2`.

## Player wrapper 196100 ignores its first argument

- Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, checked 2026-11-03 from the DLL bytes: the Chore-17 handler `0x10AE0` loads `rcx` with `lea rcx,[rip]` at RVA `0x10C7C` -> `0x67E8400` (unit manager) and calls `0x196100` at RVA `0x10CAB`.
- `0x196100` never reads `rcx`: it writes `0x7CC6720 + tribe*0x688 + 0x56C` (tribe manager) directly from the tribe argument and bit 7 of the sixth argument, then calls `0x11B520`. A hook must not identify the tribe record through the first argument.

## Native A9E is not general locomotion ability (2026-11-15) [Vanilla facts]

Installed canonical SHA-256 was rechecked as `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. The following is a static type-table and control/data-flow audit, with natural worker-position observations supplied by the current test log; it is not a complete admission contract for all civilian states.

- The native unit field `+0xA9E` (typed `GameUnit+0x442`, `N000000DB`) is initialized at `0x19A44C` in `0x19A240` from the low word of `0x3226B0 + unitType*4`. Reset `0x19C130` writes the same type-derived value at `0x19C26D`. This does not establish an idle/travelling phase flag.
- Reading the table in the installed PE gives zero for Peasant, Woodcutter, Hunter, Quarry Ox, Wheat/Hops/Apple/Cattle Farmers, and the stationary Trebuchet/Mangonel/Ballista types. Archer, Spearman, Engineer, Catapult, mobile Siege Tower/Ram/Shield, Assassin and Arab Ballista entries are one. Equal zero values therefore cannot prove equal locomotion ability.
- Audited direct admission readers are `0x118E00` (`0x118F38`), `0x11B520` (`0x11BD63`) and group action dispatch `0x122B40` (`0x122C36`). Their nonzero requirement is a group-command predicate; copying it into generic civilian movement or rescue excludes real working units.
- Apple Farmer handler `0x135E30` issues `0x196280` for its ordinary work/return states without testing this field. The common publisher `0x196280` and movement consumer `0x1855A0` likewise do not require it. The observed naturally working Apple Farmer moved between different fields while retaining zero. Detailed civilian producer/consumer branches remain in `MOAT_TRAVERSAL_ALL_UNITS.md`.
- The superficially similar store at `0x1A0C49` in `0x19D960` writes `DLL_RunTick`'s output packet (RBX derives from the `retData` argument), not the unit-array field. Its equal displacement is not a second gameplay-state writer.

## Group move of members in melee (2026-12-13) [Vanilla facts]

Installed native SHA-256 rechecked as `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Static audit (semantic pseudocode plus disassembly of the installed DLL); no runtime evidence yet.

- Ordinary path of `0x11B520` (second member loop): a member in AI state `0x6A` (melee) is ordered. `0x11BF63` `cmp si,0x6A`; `0x11BF70..0x11BF80` writes `+0x92A = (-(+0x9A4)) << 2` (16-bit), then state `0x65` (`0x11BF90`), `+0x99E = 0`, dword `+0xA00 = 0`, dword `+0x748 = 0`; at `0x11BFEF` state `0x6A` forces the `0x196280` call to the member's slot `+0x934/+0x936`. Loop 1 assigns the slot without a state test. [confirmed, disassembly]
- `0x118E00` (split/common path) skips `0x6A` members (`0x118F28`, jump to `0x118FBE`); its seven predicates `0x118EE9..0x118F4E` are the only exits between `0x119F90`'s return (`0x118EDD`) and the first order store `0x118F50`. [confirmed, disassembly]
- `+0x92A` is a signed engage pause: `0x182B00` increments it while negative; `0x195170` (melee contact, only caller `0x182B00`) requires it to be 0, otherwise it clears the opponent link `+0x996/+0x998` and `+0xA2A`. `0x196280` zeroes it only on a failed route. `+0x9A4` is the unit's base movement delay. [confirmed, static]
- Contact: `0x195170` finds an adjacent hostile unit, stores it in `+0x996`/`+0x998` (global) and, at tile centre (`+0x750 == 8`), calls `0x193B80` (`+0x74E = 5`, `+0x91E = current state`) and writes state `0x6A`; off-centre it sets `+0xA2A = 1`. [confirmed, static]
- End of the fight: the type handlers' `0x6A` case (Maceman `0x146A70`) calls `0x1853F0` after each swing; with `+0x996 == 0` it runs `0x1976C0`: `+0x74E = 0`, state `= +0x91E`, `0x196280(+0x744, +0x746)`. `+0x744/+0x746` is the request written by `0x196280` (also by the group move); combat does not change it. So a group move given during melee is resumed after the fight. [confirmed, static; runtime open]

## Slot selector 0xE1D30 and the post-flood writers 0x119EE0/0x119E30 (2026-12-13) [Vanilla facts]

Installed native SHA-256 rechecked as `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Static audit: semantic pseudocode plus capstone disassembly of the installed DLL. Corrects the start tile stated in "Admission flood and member check 0x124740" above.

- The admission flood of `0x11B520` starts at the order target, not at the leader: `0xDA590(pathMgr 0x60AD660, x = param_3 (ESI), y = param_4 (EBP), -1, -1, budget, 0)` at `0x11B914`; the growth loop resumes it with `param_7 = 1` at `0x11B993` (no new generation, continues head `+0x155F3C` / tail `+0x155F44` / processed `+0x155F58`). At the cap, `0x11BE1D` runs a fresh flood target -> leader tile (budget 100,000); zero returns 0, otherwise `0x119E30` (`0x11BE2C`). A successful `0x124740` leads to `0x119EE0` (`0x11B9C5`). [confirmed, disassembly]
- `0x119EE0` and `0x119E30` assign no slots. For every active (`+0x6E4 == 2`), non-excluded (`+0x8F8 == 0`) member they write unit `+0x93A`: `0x119EE0` = flood distance `0x5225B10[tile +0x72C]`, `0x119E30` = unit `+0x932`. The only reader is `0x123460` (called by `0x11B520` after the order loop), which for groups below 40 members sorts the member list at tribe manager `+0x72CEC8` by this value. [confirmed, static]
- Slots come from the first member loop: per member `0xE1D30(pathMgr, spacing, targetX, targetY)` (`0x11BB45`; Assassin variants `0xE0970`/`0xE0AC0`), then `++tribeManager+0x14` (`0x11BB4A`); at `>= 4000` the loop stops (`0x11BB50`), otherwise the output pair `tribeManager+0x0C/+0x10` becomes `+0x934/+0x936` (`0x11BB62`/`0x11BB6E`). Spacing: 1 for target flags bit 8/28 or the moat branch, 3 with tribe `+0x5F8`, else 2 (4 for the type mask at `0x11B520`). `tribeManager+0x14` is reset to 0 before the flood. [confirmed, disassembly]
- `0xE1D30` walks the flood queue `pathMgr+0x155F6C` from index `tribeManager+0x14` and accepts the first entry with distance `0x5225B10[t] > 0`, `(|dx| + |dy|) % spacing == 0` to the target and distance `< 4000` (`0xE1DA9..0xE1DE9`). It never compares the index with the queue tail `+0x155F44` and does not test the stamp of an accepted entry. Only a rejected entry whose stamp `0x52C2550[t]` differs from the stamp of entry 0 (`0xE1E06`), or an index above 4000 (`0xE1E04`), ends the walk with index 0, i.e. entry 0 = the target tile. [confirmed, disassembly]
- Consequence: when a group needs more slots than the flood stamped tiles that pass the spacing test, `0xE1D30` reads queue entries beyond the tail, left over from earlier searches of the same queue, and accepts any of them whose stale distance and spacing pass, regardless of where it lies. Only a stale entry that fails the test and carries an old stamp produces the designed end-of-list result (target tile, then the walk starts again at index 1). In Vanilla this needs a stamped target area with fewer passing tiles than members, because `0x124740` grows the flood until every active member stands on a stamped tile. [confirmed, static; stale content depends on earlier searches]
- `0xE0970` (call at `0x11BE92`) and `0xE0AC0` (at `0x11BB1E`) similarly accept before checking the stamp and have no live tail check. Their zero return leaves the output triple untouched. `0x11B520` resets the cursor and switches to `0xE1D30` on zero. `0x119EE0` also reads the distance grid without a stamp test. Its destination `+0x93A` is at wire `+0x2E2`, inside both the unit checksum interval and the native Chore 56 repair record. The group-size threshold in `0x123460` does not limit this write. [confirmed, FBCB9319 disassembly and unit repair layout]

### Slotless-ladder admission and the slot selector [mod integration]

- Run `.work/a/grp-accept-run/039`, step `b-moat-ladder-moat-group` (improved manual commands off): `TryAdmitLadderFloodMembers` admitted the group after the first flood of a moat island around the target (313,402). Five Macemen received the five spacing-2 tiles of the 3 x 3 area (target and diagonals), the sixth (unit 120, start (284,411)) received (285,410), Manhattan distance 36 to the target (even), consistent with a stale queue entry past the tail as described above. Its own `0x196280` then had no ladder stage to take. Fix (user decision 13.12.2026, option A): `LadderFloodSlotBound` maps a selector result at or beyond the tail, only in that ladder-admitted `0x11B520` call, to E1D30's own end-of-list output (index 0 = target; the next call restarts at 1). Contract and tests: `Pathfinding/UpdateToNewDLL.md` "Slotless-ladder slot bound". In-game check open.
