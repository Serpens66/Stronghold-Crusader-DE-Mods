# Fixes 1.25.1 compatibility [Scope: External component]

For the installed 1.26.4.0 wheat-sale crash, see the separate
[wheat startup audit](FIXES_WHEAT_STARTUP.md). Its confirmed wrong stack slot and
startup-only correction do not change the historical provenance below.

Source review date: 2026-10-07. Canonical external clone: D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\Fremde Mods\shcde-fixes-main. Clean v1.25.1 source, commit 226e2e6960ad6f5992d4f5410d701161bb1cdc77, tree f65a826f16b8cc67d0c7a8acc80f41fd06796546. This identifies the reviewed source, not the installed Fixes assembly. Native SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2 matches the installed DLL and CURRENT.json. Native conclusions below are scoped to that hash.

## Preference integration contracts

- CustomMinPopularityRequiredForBadThings requires CustomBuildAttemptsRequiredForBadThings. FixesMapEvents activates the override only when the attempt count is supplied; a minimum alone does not activate it. Our generated settings must supply both when requesting a popularity limit; attempts 100 retains Vanilla frequency. Internal popularity is scaled by 100: 5000 means displayed 50 and 9000 means displayed 90. This dependency is explicitly documented in the current Fixes README.
- Generated purchase preferences must contain complete threshold/amount pairs: BuyWoodAt/BuyWoodAmount, BuyIronAt/BuyIronAmount and BuyAleAt/BuyAleAmount. The README explicitly requires the wood pair. FixesMapEvents reads each nullable amount's Value when its threshold is supplied. With the corresponding arrays enabled, a missing amount can throw after partial application and skip later player settings. The R3 subscriber contains the error; this does not establish a game crash or complete map-load failure. Disabled arrays can skip the RHS through null-conditional assignment.
- Preserve independently supplied foreign values. Do not silently complete pairs, clamp representable modder values or infer an author bug solely from incomplete input or unusual limits.
- Native Bad Thing evaluation at 0x41280 is reached through the AIV-building path 0x51790/0x52270. It gates bad mappers 176/177/301..311 on popularity 5000 and attempt count 100. These describe Vanilla defaults, not additional limits to impose on custom preferences.

Source: src/shcde-fixes/Events/FixesMapEvents.cs, src/shcde-fixes/Config/CustomLordPreferencesEntry.cs and the current README's custom resource purchase and Good/Bad Thing sections.

## Current compatibility in our mods

- ExtendedData preference conversion reflects all public readable/writable properties. Missing properties keep constructor/property initializers, recursively including initialized nested objects. Unknown properties, unsupported types and lossy conversions fail with a diagnostic. Supplied values are compared structurally, with exact decimal-text normalization for JSON numbers; representable modder values are not clamped. Capture retains a complete round-trip check. Original save/snapshot and package checksums are verified before new canonical payloads are published.
- Snapshot protocol 3 and Trail requirements 2 carry nullable LordType. Custom type is -1; Extended types are configuration indexes. Missing identities are resolved only through a unique configuration name/checksum match. Runtime ambiguity fails closed instead of guessing from an alias.
- Fixes storage adapter validates reflection contracts: public Plugin.CustomLordPreferences dictionary keyed by case-insensitive Custom name; private static Preferences.ExtendedLords dictionary keyed by configuration LordType+1. Original objects and absence are restored to the correct store. Map _slots[9] are observed but never written; their precedence remains authoritative. Verification describes lord defaults separately from map override presence.
- Gatehouse snapshot verification keeps the pristine full handler hash and full human-block bytes. Live checks and instruction invariants only own B7C32..B7C38, before Fixes Farmer hook B7C39. The permanent decision hook and its complete displacement validation remain intact.
- AIAttackTest has a Fixes soft dependency and independent recruit/lord hook transactions. An enabled or unknown Fixes defensive-recruitment owner skips only the recruit capability. Unpublished failures roll back only their candidate; published hooks are never undone, and settings use data flags. Ordinary AIC tests remain independent.

## Siege direction guard

With EnableAIDistancedSiegeTents, the extra 5x5 structure-gap check runs before the directional restriction. The target guard returns 1 when IsPlayerIdValid(targetId) is true. For an invalid target, TryGetPlayerResourcesById returns false and also leads to return 1; a same-player target returns 1 directly. The directional block therefore remains unreachable.

Our siege integration may rely on the additional gap check, but must not rely on the directional block to prevent forward placement or guarantee engineer access. A resulting engineer blockade or pathfinding failure has not been demonstrated.

Source: src/shcde-fixes/Detours/AIDetours.cs, c_game_ai_find_valid_siege_tent_site_hook. API contract: shcde-script-extender/src/SHCDESE.BepInEx/API/GamePlayerManagerAPI.cs, IsPlayerIdValid and TryGetPlayerResourcesById (valid player IDs 1..8).

## PCL component-count integration

In src/shcde-fixes/Detours/PathingDetours.cs, sub_18010F150_hook replaces the load at 0x10F1B3 inside native function 0x10F150 when EnableExtendedPCLArray is enabled. Its generator loads the replacement table address into RAX, reads the component count into EAX using RCX as the component index, and replays the remaining original instructions. The Vanilla store at 0x10F1BA writes that loaded count to the global at 0x2E9CA14. The following instructions replace RAX with the current player context before continuing.

This describes the reviewed source/data flow, not a gameplay validation of the installed Fixes assembly.

A live entry to the separate neighbor-search routines 0x10DCB0 and 0x114760 is not established. The known chain to 0x10DCB0 is 0x40180 -> 0x114680 -> 0x10DCB0; references to 0x114760 in .rdata are unwind metadata. Do not infer dormant status for 0x10F150 from those separate routines: its recorded callers are 0x10C1C0,0x10D9F0 and 0x1102D0. Any new adapter to a native routine needs a complete active caller-chain audit.

## Native siege/search contracts [Vanilla facts]

- 0x2B080 processes up to eight configured machines in one call; machine IDs 39/40/58/59/60/77 map to crew 2/3/4/4/1/2 and mappers 190/191/192/193/194/358 through tables 2C80B0/2C80C8/2C8098. It detaches the total required crew from its siege-engineer tribe first, then calls 0x2C1B0 per machine.
- 0x2C1B0 scans unit game IDs 1..<native total>, requiring alive 2, native ushort owner==player, unit type 30, low word at GameUnit+29C==0, role+426==10, tribe+2D4==0 and AIstate+2BC!=8. GameUnit record size 490; the manager sentinel precedes the API's 0-based span.
- 0x1134D0 takes the chosen tribe leader coordinates into 0xEA760 at maximum depth 100, then 200 if zero. It passes filter 60 and tribe owner. Final checks use center minus 1 in each coordinate, the active-coordinate grid and origin logic mask 4A5014B1 before 0x6D580; later 0x11E960 links the created tent.
- 0xEA760 uses FIFO/visited traversal, fixed direction masks and packed per-row neighbor deltas. The Y table at 2D2E54 uses eight-byte stride (EA9A3/EAAA0), giving [-1,-1,0,1,1,1,0,-1]. Traversal starts at depth 1 and tests sites only after current depth>4. The native filter reads a signed Int16 player tile metric, selected via 2EA70DC+player*177BC, at 5759230+selector*320800*2; this is not PathConnectionGrid/PCL. Eight footprint neighbors exclude the center; reject logic mask 4A7014B1 unless the tree helper allows its bit 1000, reject bit 4, structures and units, and require height range < 12. Fixes adds its callback at that footprint check. After acceptance the traversal enqueues unvisited neighbors. No RNG occurs in this path.
- 0x107160 reads the tile organism index, then signed native vegetation state at manager+id*9C+6A. It allows state > 4 except 15. Record header 1A and GameVegetation.AliveState offset 50 explain that address.

Function names/role associations remain candidate-level where the semantic database has not confirmed symbols. A search model alone does not prove accessibility, successful mounting or causal attribution; selected-leader and relevant-state equivalence must be established before drawing those conclusions.

## Evidence limits

Static source behavior and natural-gameplay consequences are separate claims. The siege finding above has no demonstrated gameplay failure; the reviewed PCL value flow has not been validated in a gameplay test of Fixes 1.25.1. Do not create additional testmods, gameplay evidence or author reports without a new user request.

## Fixes 1.26.0 source compatibility review, 2026-10-08

Canonical clean clone HEAD 64c0637; diff against v1.25.1 adds SmarterSiegeLaddermen,
two inline hooks, distance-map logic and a cache reset. The earlier preference,
distanced-siege-tent, capture and PCL implementations are unchanged by this diff;
their documented constraints above still apply. This is source compatibility evidence,
not an installed-Fixes gameplay test.

New hook signatures uniquely match executable-section RVAs 0x111C00 (objective
selector) and 0x6A5D0 (attachment ranking) in the unchanged native hash. Released
workspace mods do not own these entries. EnemyBridgePathTest does instrument
0x111C00; the user explicitly excluded its source changes and installation from
this update. Do not interpret its existing package as compatible with Fixes 1.26.0.
The additive Extender BFS delegate and provisional objective storage are not adopted
by our update; the physical storage limit is not a confirmed semantic table capacity.

## Current Fixes 1.26.3 source review, 2026-10-08

Canonical clean clone v1.26.3: commit cbabdecac15a6e81cb45404f1a3501a4856dae39, tree 185f84b1fa6fc2faad793f2980a18d38599290e0. This supersedes the current source identity; the 1.25.1 and 1.26.0 sections above retain their historical provenance. No installed-Fixes assembly identity or gameplay result is inferred from the clone.

The full v1.25.1..v1.26.3 source diff preserves the documented popularity dependency, purchase pairs, distanced-siege-tent direction behavior, capture hook and PCL flow. SmarterSiegeLaddermen adds two inline hooks, distance-map/reset logic and a 16 MiB native state block. Their signatures uniquely resolve to 0x111C00 and 0x6A5D0 in the unchanged canonical native DLL. Release mods own neither entry; none of the 35 changed Extender engage-range spans overlaps them. EnemyBridgePathTest remains excluded due to its existing 0x111C00 ownership; its unchanged package is not validated with current Fixes.

The ladder search invokes BulkPathingDetours.c_game_pathsearch_bfs_ignoring_dynamic_occupancy and consumes shared WalkGeneration, WalkGrid, CertainPathGrid and AIPlayerObjectiveStorage scratch state. This is process-global mutable pathfinder state, not a pure read-only route query suitable for arbitrary reentrant consumer use. Our mods do not adopt this BFS path. These are source/data-flow findings, not demonstrated gamebreaking failures. No additional testmod or author report is introduced.

## Fixes 1.29.0 compatibility implementation, 2026-10-23

Source observation: the canonical clean clone and upstream main/v1.29.0 identify
commit `29c9a5dd6b05b4bf62e24916c20e9bfc49ac5c6e`, tree
`539287f9790310a215afde0035af61d8fc76c55b`. Installed canonical CrusaderDE.dll
still has SHA256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The external source trees were read only. Source compatibility, offline tests and
successful compilation do not establish in-game or real multiplayer behavior.

### Preference inheritance and native identity

Fixes `Config/Preferences.cs` resolves map `_slots` first, then a selected Custom
Lord's own named entry, then the AIC base's named entry, the base Extended entry,
and finally the selected Extended entry. Map loading also merges its overrides
over these defaults. The base comes from the selected AIC's `opponent_type`;
the displayed Lord name or the current lobby slot cannot substitute for it.
The native feature audit traced `DLL_RegisterSkirmishUser` at RVA `0x86550` and
`DLL_SetExtendedLordConfig` at `0x87350`, including the AIC copy through `0x7140`
and `0x1A8EE0`: assignment/speech fields change, while the configuration's initial
`opponent_type` remains available to Fixes' base lookup. The selected managed
configuration is checksum bound. Its `lordData` and `opponent_type` members were
also verified public in the real installed Assembly-CSharp.dll; ExtendedData's
managed preflight now checks both contracts.

ExtendedData 1.0.17 retains the meaning of `FixesJson` (selected Lord's own entry)
and captures additional sources separately, including explicit missing entries.
`FixesSources = null` is incomplete historical information; an empty list is a
complete capture without additional dependencies. Snapshot/Trail formats write
version 4; package manifests write version 2 with an independent source digest
and an explicit embedded-Trail marker. Historical formats and verified historical
digests remain readable. Package readiness checks identities, direct and inherited
digests and actual applied values, even if a prior READY acknowledgement exists.

Source requirements are merged across selected configurations before writes.
Contradictions are rejected, and original objects and original absence are retained
for rollback, selection changes and session end. Fixes `_slots` is never written.
Host/local migration projects stored direct and inherited entries first and reads
current host originals only for missing information, including when a previous
selection is still overlaid. Clients accept the completed host snapshot rather
than deriving sources themselves. Migration logs the loss of historical inheritance
information with a timestamp and persists only on normal save/export. Trail saves
now include their applied snapshot. Multiple initialization phases reuse the already
acknowledged values. Unresolvable old Lord/AIC identities fail explicitly.

### Diagnostic hook conflicts and targeted startup gates

Fixes' expanded defensive positions entry at `0x53D00` overlaps ActiveAIVDetector's
final-selection detour. ActiveAIVDetector 0.10.3 has a Fixes soft dependency and
skips only that detour when `[AllowExpandedDefensivePositionsPatch] Enabled` is
true or cannot be verified. Oracle, validator and trace installation remains
independent; disabled final capture produces no misleading missing-selection
reports. A startup Error names `fixes.cfg`, `Enabled = false` and the required
restart. When permitted, live bytes are checked before installation.

The Fixes farmland patch spans `[0x58B12,0x58B2E)`; the optional WoodSiteGuard
occupies `[0x58B26,0x58B2E)`. AICoarsePathComponentFixTest 0.1.2 checks
`[FixPlacementSelectionNotAccountingForFarmland] Enabled` before constructing
the guard, allocating its stub or patching the site. Enabled/unknown states skip
the guard with the same actionable Error policy, while coarse observation and
the independent outcome observer continue. Its existing exact live-byte check
and permanent publication rules remain in place. Neither gate changes foreign
settings or foreign/published hooks, and this implementation adds no native hook.

The other newly reviewed Fixes sites (`0x55D43`, `0x2BC40`, `0x2FE20`, `0x3E850`,
`0x10E26E`, `0x11F0E5`, `0x11BB38`) introduce no new production-mod ownership
overlap in the reviewed workspace. AIAttackTest still independently suppresses
its recruitment capability when Fixes owns that comparison and validates live
bytes. Current EnemyBridgePathTest `OwnsEntry` excludes both `0xE49D0` and
`0x111C00`; its remaining owned entries and relevant attack-body bytes are checked
before hook preparation. This supersedes the historical 1.26.x exclusion above
for the current source, without claiming a joint gameplay test. CastlePlanner
requires no behavior change for this update. No runtime changes were made to
AIAttackTest, EnemyBridgePathTest or CastlePlanner.

### Verification scope

Evidence and build/install records are under `.work/a/fixes/001` in the local
workspace. ExtendedData behavior tests cover source priority, checksum-bound
different bases, explicit absence, shared conflicts, migration, selection restore,
one-shot write failure rollback, historical formats, separate digests and save/
Trail roundtrips. FixesCompatibility.Tests compiles the actual canonical external
preference schema and tests nullable values, absent/enabled/disabled/unknown config
states and changed live bytes. Both runtime projects compile against actual game,
Extender and validated APIShared references. Diagnostic wiring guardrails are
bounded source checks, not a native runtime proof.

The generic scoped permanent-patch scanner flags the testmod's pre-existing
`VirtualProtect` startup writer; it has no dedicated exception for this experiment.
Its own `verify.ps1` and manual call-path review check the initial publication and
unpublished-candidate rollback; the new setting gate precedes that entire path.
This is a scanner limitation, not permission to toggle published patches. No game
or multiplayer session was run as part of this implementation.

### Additional review and ExtendedData 1.0.18, 2026-10-23

The managed map-default path has an additional named lookup: Fixes
`Preferences.Load` consults `CustomLordPreferences[name]` for Extended Lords as
well as Custom Lords, whereas ordinary `TryGet` consults that selected name only
for Custom Lords. The Extender obtains this name from the selected restart/lobby
slot through `GetCustomAILordNameByPlayerId` / `GetGenericSlotLordName`. ExtendedData
now captures the Extended selection's named map-default source, including absence,
alongside its ordinary AIC-base sources. Equal selected/base names share one entry.
The selected Extended entry retains its original `FixesJson` meaning. Fixes' map
slots and merge precedence remain unchanged.

When an embedded Trail uses a different registered media provider, the captured
map-default entry follows the selected media name. The old name remains a source
only when the AIC still needs it as its base. Contradictory map/base identities
reject preparation before mutation; preparation failures remain inside the normal
launch-blocking error path. Regression cases verify named values, explicit absence,
original reference restoration, migration, media remapping and shared base names.

Local-values save validation now checks the current dictionary values in addition
to the historical source digest. Comparing a saved digest to its own saved source
list alone cannot detect changed or additionally present local defaults. The same
live-source comparison is used by ordinary applied-snapshot verification.

Fresh review evidence is under `.work/a/fixes-review/001`: 87/87 ExtendedData tests,
122 Fixes startup/schema assertions, 76 AIAttackTest assertions, scoped EnemyBridge
verification and ExtendedData source/member preflights passed. ExtendedData 1.0.18
was built against the previously validated isolated SDK and installed with all 34
package hashes checked. The other 458 previously installed ActiveAIVDetector and
BugfixesAndQoL files were unchanged. Testmods were not installed; game/MP acceptance
remains open.

The unscoped EnemyBridge/Coarse verification scripts also invoke a workspace-wide
scanner. In this review that scanner rejected concurrent, unrelated APIShared
`src/Projectiles/PlagueNativeCode.cs` executable-memory code. Scoped EnemyBridge
verification passed; Coarse's dedicated checks reached that final global scan,
but its complete unscoped script is not recorded as passing. Those external work
in progress sources and scanner expectations were not modified. Build warnings
remain the existing linked JSON type-name collisions and an unused field; no
compile errors occurred.

### AI harassment delayed-order ABI review (2026-11-13)

This dated check concerns the installed Fixes1.29.1 assembly, SHA256
`BE7D8E42AEE2C8FEF400A701472F5481A0A6F864E4DDAB54182302465DAE19C0`,
and installed RedBird.X64.dll, SHA256
`E085B83B2B87B5D2142C980090D8D9EC616A90A443BD125C17B41E0BB47A44EB`.
It does not update the older canonical clone's source-review identity above.

At the hash-bound native call site0x2EFCB, Vanilla includes a MOV of EAX into
`[RSP+0x20]` before calling order15. Fixes replays only the first two displaced
instructions before its six-argument X64FastcallSafe wrapper. It also requests
FromOriginalStack indices0 and1, whose audited implementation reads original
RSP+0x28 and+0x30 (function-entry convention). At this inline call site, native
arguments5/6 instead occupy+0x20/+0x28. Recorded delayed calls consequently
included target global0 and a6=15. Merely replaying the omitted MOV would not
correct the additional eight-byte argument shift.

This is a separate argument discrepancy, not sufficient proof of the reported
crew-duplication cause. The tent branch of native order15 reads the current
building's actual global into Engineer+0x6F8 and repurposes its parameter5 for
required crew. The live duplicate arose later from the state6 automatic
crew search selecting already bound role22 engineers; see the Vanilla
`SIEGE_ENGINEER_CREW_TIMEOUT.md` audit. Do not attribute that confirmed failure
solely to a zero GID in the delayed order. No Fixes patch or replacement was
introduced for this separate ABI observation in the engineer correction.

## Fixes 1.31.0 compatibility review, 2026-11-19

Canonical clean Fixes clone and public upstream main/v1.31.0 resolve to
`fca8dcf6e392837b1b192841d05c943b4375e026` (verified with `git ls-remote
upstream refs/heads/main refs/tags/v1.31.0`). Complete diff from 1.30.0
`0870146` adds only the default-enabled configuration
`FixTradePostsRequiringAccessPointForAssignment`, its building inline hook,
and release documentation. Preference schemas, XAML, dependencies and existing
features are unchanged. This review concerns that update delta, not a new
acceptance of all historical Fixes features.

### Native assignment path [Vanilla facts]

Canonical installed native SHA256 still matches CURRENT.json:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
All 186 exported instructions of 0xD0630..0xD097B matched the installed PE.
The audited path is building construction 0xB47E0 (plus gate assembly 0x74DA0)
into special-building registration 0xD0630, with replacement/removal 0xC4290.
The four arguments are player-manager base, one-based building ID, player ID,
and special-building category. R15 preserves the building ID, R12 the player
and RBP the category. Registration retains the category-specific duplicate/
replacement branches, computes coordinates, checks unsigned coordinates <=799,
and tests the active tile byte at 0x3A11EA4. Success writes building ID,
coordinates, packed tile ID and region value; failure keeps its failure flag.
The constructor writes type at manager+ID*0x32C+0x12E; the API record starts
at manager+0x5C, so its type field +0xD2 addresses the same word.

### Update integration and limits [mod integration]

The new pattern uniquely matches 0xD08E8 in the installed executable section.
Installed RedBird.X64 SHA256 is
`E085B83B2B87B5D2142C980090D8D9EC616A90A443BD125C17B41E0BB47A44EB`.
Its AddInline default minimum is14: CMP9+JZ2+IMUL7 displaces18 bytes,
[0xD08E8,0xD08FA), with automatic return at0xD08FA. The source comment's
0xD0902 is not the actual return with this backend. No exported direct target
enters that span's interior. The generator preserves RCX/RDX and stack balance,
checks the current building type and bypasses only the active-tile test for a
tradepost; other types retain the original comparison and branch0xD095F.
Coordinate bounds and all registration writes remain outside the changed test.

No new ownership overlap was found in current production mods, APIShared's
site registry or Extender detours. APIShared prices0xCEB10/0xCEB90,
AI sells0x3F1F3/0x29723, BFQoL market validator0xD7080,
packet tail0xD7324, storage call0xD7119 and statistic0xD0484 are separate.
Our market UI/trading guards use selection/type/owner and trade state, not
an accessible entrance. Spectator's MapperCamera reads r_TradePostId and
validates building identity, type, owner and position, consistent with the fix.
ExtendedData preferences and SerpPresets require no update for this delta.

Reviewed sources: mod develop HEAD75170c27e (pre-existing Spectator working
changes included), APIShared dev/Serpens66 HEAD2466ddc8f, Extender HEAD7c3a25279.
No runtime source, external tree, installed package or setting was changed.
Installed Fixes remains1.30.0.0, SHA256
`5CB9272C9D06E2784B15208DD0BE85BFEE381D8C7C7E9D9D2D389115E389C388`.
No confirmed incompatibility introduced by1.31.0 was found. Static source,
PE-byte and backend checks do not establish joint in-game/editor/save/MP
acceptance of1.31.0; no game test or installation was performed.

## Fixes 1.31.1 compatibility review, 2026-12-03

The clean canonical source tag is `407d53f`. The diff from v1.31.0
`fca8dcf` changes the expanded defender order and the AI wall Pre handler.
BuildingDetours.cs changes only whitespace. Preference, configuration, save and
UI contracts are unchanged in the diff. The installed Fixes assembly was
1.31.1.0, SHA-256 `56C006DC4FDBBACE99C1082DD745141FC0E7D29DECDFE7E3B152E8E519671DA4`.
The native image matched CURRENT.json. Installed Extender was 2.15.0.0.

The signature uniquely resolves at 0x3E9EA in the executable section to the
filtered group order at 0x11DD10. Vanilla's 0x3E850 selects a populated position
and either calls that helper with the native tribe manager, tribe ID, tile X/Y
and flag zero, or retreats via 0x3E940. The filtered helper recomputes member
exclusion and calls 0x11B520 only when a member qualifies. The downstream group
move still reads the exclusion mark. Fixes uses this same call for the extra
positions after its existing destination and reachability checks. No new patch
site is added by this call. Pathfinding and APIShared still receive the
downstream group-move path when a move is issued. BugfixesAndQoL's AIV exclusion
and recruitment decisions are at 0x5471F and 0x40C97, respectively. The
existing ActiveAIVDetector gate for Fixes' 0x53D00 ownership still applies.

Fixes now checks the owner before the wall destination lookup and skips missing
entries. With a live Keep it routes a covered ordinary Default-profile unit to
the Keep origin. Its installed Extender setter writes position fields only.
The old terrain height and old occupancy chain are not updated by this call.
A ground unit sent to an elevated roof therefore has inconsistent placement
immediately after the call. The native relocation baseline describes the
separate height and unlink/relink operations in TRAPPED_UNIT_RESCUE_AUDIT.md.
The previous setter had the occupancy limitation at ground destinations too.
The fallback search can return the original entrance when it finds no free
tile within 15 tiles. Subsequent in-game consequences were not reproduced.

The existing startup at 13:45 with Fixes 1.31.1.0 and BugfixesAndQoL 1.0.251
registered expanded guarding spots (LogOutput.log line 32617). At
13:45:14.211 it logged FIXES_INTEGRATION_INACTIVE and TRAPPED_UNIT_RESCUE
UNAVAILABLE (lines 34106 and 34110). The actual wall closure fingerprint was
`87D50AD2CD3F06816614A91B834D595122C43982BEDFB1E8E9DDBA7BC86A9642`;
BugfixesAndQoL accepts `33E2D9BCABB08CA26049001C6CC6AD68DE2DFF35B053EF9ED035B947159AB582`.
The guard rejects the updated handler before registering wall suppression and
the moat-worker guard. TrappedUnitRescueFeature aborts before registering
recovery and switches off its mounted-Keep correction. The recorded 13:44
startup with 1.31.0.0 reported the integration ready (line 31407). No runtime
source, installed package or settings were changed and no new game test ran.

### BugfixesAndQoL compatibility and gameplay verification, 2026-12-03

The two audited wall closures are accepted individually. Fixes raises
`OnAIBuildWall.Pre` before the native wall original observed by APIShared.
BugfixesAndQoL now suppresses that Pre handler when active in the identified
local world with the AI-wall source available. Wall Post still runs; the native
worker guard stays scoped to recovery calls. The independently qualified
mounted correction retains its own mission gate. No APIShared source changes
were needed.

On the same Rat Default1 layout, the unmodified Fixes 1.31.1 Pre handler moved
the archer (ID/GID 11/387) from tile 172026 to the elevated Keep origin 165001
before the wall original. The old tile still linked the archer and the Keep
tile did not. The mismatch persisted through the cumulative 80 observed ticks.
A move command made the original archer walk, but the stale source link
persisted through the 120-tick command observation. Both tile-height samples
were 8, so this run proves the occupancy mismatch rather than a numeric
height mismatch. An uncrewed catapult was moved to the camp tile, also with
the stale source link and no destination link.

With rescue active, the same archer stayed on the source until construction;
Fixes Post produced the configured 47 plus terrain height 8. Production
recovery moved the original to adjacent ground 622,413, with source membership
zero and destination membership one. Its new movement order reached the target.
A controlled Knight on a separate elevated Keep2 roof reached the verified
camp exit with the same identity and tribe and coherent occupancy. The four
published Fixes rider stubs contained the corrected 0x187110 call. The same
series also confirmed an independent AIV drawbridge rescue. Test evidence is
under `.work/a/fixes-1311/001`, run `346defcddaba466f85a0645097eb20a3`.
The original plugin layout and settings were restored.

The same production wall and AIV drawbridge trials also passed with Fixes
1.31.0 (including custom wall height Post) and with Fixes absent. The offline
fixture passed against both real Fixes assemblies. No new editor or multiplayer
run was performed.

### Older compatibility findings rechecked against 1.31.1, 2026-12-03

The shared Fixes source fixture passed 122 assertions against the canonical
1.31.1 clone. The wheat emitter still requires the existing APIShared repair.
The installed combination reported `Fixes wheat CORRECTED` during startup at
20:46:42.135 local time. The existing AIV-selection, WoodSiteGuard and defensive
recruitment exclusions still protect the optional diagnostic hooks. Fixes'
extended PCL capacity is published to the Extender and consumed by the mods'
existing PCL API path.

The siege direction check still has an unreachable branch. A resulting
gameplay failure remains unverified. The delayed harassment wrapper at
`0x2EFCB` still reads the wrong stack slots. For order `0xF` in
`0x11E960`, the native tent branch overwrites argument five with required
crew before using it, does not consume argument six, and reads the current
building's global ID directly. This particular discrepancy does not explain
the separately reproduced crew alias. The Extender clears the shared
deterministic timers on map unload.

### Delayed harassment-order correction in BugfixesAndQoL, 2026-12-03

The canonical native span at `0x2EFCB` is 24 bytes (instruction lengths
8, 7, 4 and 5). The original store at `0x2EFDA` places EAX in caller
`[RSP+0x20]`, the earlier store at `0x2EFAE` puts EDI in `[RSP+0x28]`,
and the direct call targets `0x11E960`. The basic block continues at
`0x2EFE3`. There is no branch into the overwritten instructions. The
continuation reinitializes its volatile inputs and compares values before
its next conditional branch.

BugfixesAndQoL changes the reviewed Fixes managed emitter before the existing
inline hook is published. With the host master setting active, it emits the
missing store and temporarily bases RedBird's normal stack-argument copy one
slot earlier. The two words now come from the original caller's `+0x20` and
`+0x28`. The same delayed callback, configuration, register preservation and
original fix option still apply. The master-off path emits the original
Fixes call. The native regression fixture executes both emitted branches and
verifies all six input arguments, RAX preservation and callee stack alignment.

The corrected emitter ran during both Fixes 1.31.1 gameplay starts in
`.work/a/siege-dir/001`, before Fixes published the existing native hook. The
published stub continued using the same delayed callback.

### Singleplayer siege-tent direction comparison, 2026-12-03

A controlled singleplayer fixture executed the actual native search at
`0xEA760` with the installed Fixes inline callback and a real existing
siege tent at (612,402). The same search origin (605,407) and enemy keep
(236,429) were used in both starts. With the BugfixesAndQoL master switch
off, the search selected (605,402) toward the enemy, inside the existing
tent's eight-tile neighborhood. With the correction active, an enemy
target caused it to choose (602,402), outside that neighborhood. An invalid
or own-player target retained (605,402) in both cases. This confirms the
site-selection effect in the running singleplayer simulation. The fixture
invoked the search directly and did not wait for a natural AI build order.
The installed layout and user data were restored after both starts.

The final mission gate also requires common multiplayer capability readiness.
The singleplayer repeat with this gate passed in both settings
(`f018da6ace8d4088b60378a17ad0e8f2` and
`c10eef38a7474b87a63cd1876582df25`). Both started with the same package and
terrain. The multiplayer readiness and fallback cases remain on the two-peer
acceptance list.

### Full AI-wall recovery in SP and multiplayer, 2026-12-03

The temporary direct-MP/local-only ownership boundary was superseded at the user's request. BQoL now uses the same complete rescue in every identified mode and owns Fixes OnAIBuildWall Pre in an agreed full multiplayer world too. Active orders, civilian removal and idle moat escapes are included; custom wall-height Post remains unchanged. Its new full-rescue-v2 agreement is distinct from the former ground-v1 subset. Native actions run once per peer at the same map tick without an extra host command.

A complete early-captured resync record retains all causal proofs and exact private ownership/scheduler/clock state; private preparation precedes reference publication and local-world rebinding. APIShared0.86.0 carries declared records up to16MiB (64MiB aggregate) using the existing bounded chunks and repair protocol. The shared capacity increase is additive, not a payload-schema change. Existing small consumers and their own limits remain unchanged. The separate original Fixes occupancy issue remains applicable to original Fixes behavior; it is not claimed fixed here. At the time this note was written, two-PC runtime and resync testing was still pending. See the [subsequent Windows acceptance](../../../../../BugfixesAndQoL/docs/TrappedUnitRescue.Acceptance.md#windows-mehrspielerabnahme-vom-07-dezember-2026).

### Ox tether entrance context in Fixes 1.31.1, 2026-12-08

The Fixes 1.31.1 package with SHA-256 `56C006DC4FDBBACE99C1082DD745141FC0E7D29DECDFE7E3B152E8E519671DA4`
uses two independent options to patch `0xBB3D0`. `EnableWorkersKeepPCLDependencyOriginFix`
at `0xBB44D` replaces the Keep's region with that of the current-context unit, allowing
whitelisted worker types without checking their workplace. `EnableStuckOxGruntsFix`
at `0xBB9A7` adds a route test from the current-context unit to the Vanilla fallback pass.
The context is shared scratch at `0x9302C4`; the selection export also writes it through
`0x19A7E0`. It is therefore an unsuitable origin for the building-owned ox respawn search.

The 16:36 Koop `6.0` recording showed five host-only ox spawns followed by RNG divergence
and resync. At the first search (tick 212976, ox tether 519), candidate (516,384) had the
same tile inputs and region 1. The effective source regions were 80 and 174, yielding
native route results 1 and 0 respectively. HumanUnitInvulnerability 0.1.1 remained active
when both Fixes options were disabled for a 215000-tick control without a resync.
A no-input control with both options enabled was also clean, so the controls alone did
not reproduce the triggering difference in ambient unit context.

**[Vanilla facts]** The ox tether handler `0xAD180` calls `0xBB3D0` at
`0xAD373` to find the spawn entrance and at `0xAD475` to restore the normal entrance.
`0xBAD50` preserves the ox search with an explicit reference coordinate pointing to the
same Keep tile. It omits the first-pass type bypass after failed connectivity, which
is zero for the audited ox type. On the FBCB9319 image, 112 private machine comparisons
with controlled route responses verified equivalent results 0/1/2 and identical written
coordinates for both expansions with the canonical ox table entry.

### Koop 6.0 with the ox-spawn correction and worker tracing, 2026-12-08 22:47 CET

The eight paired resyncs secured during the session fall into two groups:

- At simulation ticks 214760 and 231560, the ordinary worker-assignment path
  `0x190B30 -> 0xBB3D0` evaluated ox tether 545 (global ID 14026) for a quarry
  grunt. Both peers chose the same peasant in each event (863 and 3111
  respectively). The host used the region 113 of its ambient unit. The client
  used region 80, distinct from its ambient region. On entrance candidate
  (512,375), both peers had identical flags, height and destination region 1.
  Their first route tests returned 0 and 1, respectively. Only the client
  completed the assignment. The dedicated ox-spawn correction does not cover
  this caller. The resyncs at 214808 and 231612 repaired the recorded category,
  building and unit discrepancies. At 231600 a pitch rig (slot 535, AI 5)
  also showed a client-only worker, without a corresponding decision trace.
- At 224212, 228816, 232012, 236612, 267612 and 275412 the first divergent
  regular checkpoint showed a new cattle or apple farm at (430,542).
  Hosts and clients agreed on the farm identity and owner (AI 4, 6 or 7
  across occurrences), and both worker slots were empty. The observed difference
  was the stored entrance: (0,0) on host and (431,545) on client. Only the building
  category differed at those regular checkpoints. The divergence persisted in
  the post-repair checkpoints. The traces do not identify the exact call that
  first wrote the coordinates. The initial construction search is a candidate.

**[Vanilla facts]** The ordinary building constructor `0xB47E0` initializes the
entrance cursor through `0xBACC0` and calls `0xBB3D0` with ordinal 1 and expansion 0
before its type switch. That search writes the same coordinate pair sampled
at building record offsets `+0xFE/+0x100`. The reachability recheck `0xC90E0`
can also write the pair through `0xBB3D0` when its cached-entrance check fails.
Worker-only tracing cannot distinguish those writers for an unstaffed farm.

The completed manual session contained 13 resyncs. The five further resyncs
repeated the same farm-entrance split at (430,542). In a controlled replay
from `6.0`, the apple farm of AI 7 at that position was constructed at tick
216371 and rechecked at 216464. With both Fixes hooks active, the host and client
recorded 28 rejected regular routes and a failed fallback. With only
`EnableStuckOxGruntsFix` disabled on both machines, the host recorded the
same observed route inputs and regular results, followed by successful fallback
result 2 at (431,545), exactly the manual client's earlier coordinate. Both search
callsites showed the change. The fallback hook uses the ambient unit position
even when the captured slot is within bounds but has no live identity. In the
control the ambient slot was 4306, identity 0, tile 0, region 0. Vanilla's route
query `0xE2610` returns 0 with source region 0 and nonzero destination. The vanilla
fallback does not require that route. The historical manual capture did not
record the ambient unit at the farm calls, and the controlled setting change
did not reproduce a peer split.


### Shared worker and farm correction, 2026-12-08

The hash-bound BugfixesAndQoL correction for Fixes MVID
335354dd-f147-4b9c-947f-477ec936e480 covers the ordinary worker, ox spawn, farm
constructor and reachability recheck callers of 0xBB3D0. It uses 0xBAD50 with
the owner's original Keep-door reference for the 25 building types with positive
employment-role rows through STRUCT_WATERPOT. Their first-pass bypass entries at
0x2E4FE0 are all zero. In 5,600 differential comparisons against the pristine
0xBB3D0, every audited combination matched the route argument sequence, result,
written coordinates, scratch and cursor. The explicit path avoids both Fixes
changes at 0xBB44D and 0xBB9A7 for covered calls. Other building types continue
through the existing function. The publication span [0xBB3DF,0xBB3EF) starts
after DesyncTest's entry displacement and has no incoming interior references
in the native baseline export.

In paired Koop 6.0 run paired-0583ef55dbeb, with both external Fixes options
still on, the worker call at tick 214760 assigned worker 2271 to ox tether
545 and returned entrance (512,375) on both sides. Apple farm 674 at
(430,542) stored entrance (431,545) with result 2 at construction tick
216371 and kept it with result 2 at recheck tick 216464 on both sides.
DesyncTest recorded the caller and result, with no route events inside
the bypassed body of 0xBB3D0.


### Farm construction versus tick sampling, 2026-12-09

At the same tick, an observer of the structure layer and a native constructor hook can see different phases of building creation. Qualify construction using the recorded callsite, owner, origin, global building ID, return value and written entrance. Compare the subsequent reachability call and the structure-layer sample as separate observations.

Hotfix 1.0.43 candidate run `paired-5691bb9aedc0` with Fixes 1.31.1 demonstrated this on both peers. UiAcceptance read an empty origin (430,542) at tick 216371. The constructor callsite `0xB4D08` recorded the same tick, AI owner 7, apple farm slot 674 and global ID 694578. The call returned 2 and wrote (431,545). At tick 216464 the reachability callsite `0xC92BD` returned 2 with the same coordinates, and the structure layer contained that farm. A missing building in an earlier tick sample is insufficient evidence of an absent or later constructor call.

Evidence in workspace paths `.work/a/paired/183` and `.work/t/hotfix-fixes-Farm/001`, including `farm-comparison.json` and the capture hashes recorded before the raw captures were removed. The native pair comparison passed. The archived runner result marked the two recorder lifecycle info messages on each peer as desync lines. Each capture manifest reported zero incidents. The historical runner result is preserved.

### Manual Koop 6.0 follow-up, 2026-12-09

The installed BugfixesAndQoL build
BD5FFA33D9C404A4EE6647EFF5481B6E2F3717E2C7A5A8A01B6FED074705E747
was verified on both PCs. Both recorders reported zero incidents through
tick 263936. In the manual follow-up with wall and tower demolition, the
client closed its capture at tick 279124 with zero resync attempts.
The host recorder discarded its control capture after the run. The final
interval is covered by the client record.

The earlier, direct [wall-demolition overlap](AREA_DEMOLITION.md#multiplayer-capture-of-2026-12-08-mod-integration)
was a different mechanism: a local pending flag changed batch eligibility.
For the delayed ox and farm cases documented above, no direct causal chain
from a demolition command to the later access search was established.
