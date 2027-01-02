# Native update contract: Bugfixes and QoL damaged health bars

Native contracts of commands, routes, formations, the Shift queue, troop movement, gate routing and Assassin
routes moved with their code to `Pathfinding/UpdateToNewDLL.md` (2026-11-07).

## Korrekturen für den externen Fixes-Mod

Der Host-Schalter `EnableFixesModCorrections` ist standardmäßig aktiv. Alle hier gelisteten Simulationskorrekturen benötigen den Hauptschalter und ihre jeweilige Option im externen Fixes-Mod. Die lokale Lobby-Routingkorrektur für `SuppressMessages` bleibt eine separate Zuständigkeit.

| Korrektur | Implementierung | Option im Fixes-Mod |
|---|---|---|
| Gebäudezugänge, Arbeiterzuweisung und Ochsen | [FixesBuildingEntranceCorrection](src/FixesCompatibility/FixesBuildingEntranceCorrection.cs) | `EnableWorkersKeepPCLDependencyOriginFix` oder `EnableStuckOxGruntsFix` |
| Ausrichtung von KI-Belagerungszelten | [FixesSiegeTentDirectionCorrection](src/SiegeCrew/FixesSiegeTentDirectionCorrection.cs) | `AIBuildDistancedSiegeTents.Enabled` |
| Störangriffe von KI-Belagerungszelten | [FixesHarassmentOrderCorrection](src/SiegeCrew/FixesHarassmentOrderCorrection.cs) | `HarassingTentIdleEngineersFix.Enabled` |
| Falscher Extender-Error `TryGetTribeById [0/…]` nach einer Torhaus-Eroberung ohne Tribe (Fixes' Zielwahl liefe ohne Wirkung; der Prefix überspringt nur diesen Fall) | [FixesCaptureTribeCorrection](src/FixesCompatibility/FixesCaptureTribeCorrection.cs) | `SmarterSiegeAssassins.Enabled` |
| Beim KI-Mauerbau überspringt `BuildSafePositionMap` die Abfrage eines noch fehlenden Bergfrieds (ID 0). Der Lagerfeuerplatz bleibt erhalten. Bei Updates die einzelne Abfrage von `r_KeepId` und das Verhalten bei fehlendem Gebäude prüfen. | [FixesKeepLookupCorrection](src/FixesCompatibility/FixesKeepLookupCorrection.cs) | `UnstuckUnitsOnAIBuiltWall.Enabled` |
| Rettung berittener Einheiten am Bergfried | [MountedScannerEarlyProvider](src/TrappedUnitRescue/FixesMountedScannerCorrection.cs) | `EnableMountedUnitsKeepRecovery`, zusätzlich `EnableTrappedUnitRescue` in BugfixesAndQoL |

### Gebäudezugänge in Fixes 1.31.1

On native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`,
the gate at `0xBB3DF..0xBB3EF` is after the argument home stores and before the
first stack-changing instruction in `0xBB3D0`. It operates before the two Fixes
hooks at `0xBB44D` and `0xBB9A7`. A handled search returns through Win64 to the
original caller. Pass-through replays the eight register pushes and `sub rsp,0x78`.
The DesyncTest entry span `0xBB3D0..0xBB3DF` is adjacent, and its constructor
and recheck probes remain at `0xB4D08` and `0xC92BD`.

`0xBAD50` uses the same three-pass entrance search with explicit origin X/Y in arguments
five and six. It omits the first-pass type bypass after failed connectivity. The audited
bypass table at `0x2E4FE0` contains zero for all 25 positive employment entries
in `0x2E4E20` through `STRUCT_WATERPOT`. Those types receive the correction.
The ox tether handler `0xAD180`, worker assignment `0x190B30`, building
constructor `0xB47E0`, and reachability recheck `0xC90E0` consequently use
the same stock reference. To supply it, read the building type and owner from
`0x64CCBB0+0x5C+slot*0x32C` at record offsets `+0xD2/+0xD6`; read the
Keep entry tile at `0x379AFB0+owner*0x583C`, use the packed-tile inverse Y table at
`0x3AAE2A4`, and subtract the row base at `0x402FF2C+y*12` to obtain X.
The complete explicit search body and the two type tables are checked against
the pristine image before publication and at the mission boundary. Agreement
`building-entrance-fixes-v2` prevents one-sided activation in multiplayer.
Fixes 1.31.1 is identified by its audited
assembly module ID.

In Koop 6.0, the first Fixes hook made ox respawn and worker assignment depend
on the region of a peer-local context unit. The second could veto the vanilla
fallback for a farm entrance because it also tested a route from that unit,
even if its slot had no live unit. The host and client could therefore write
different worker assignments or entrance coordinates for the same building.
See the [capture analysis and validation](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/FIXES_COMPATIBILITY.md#ox-tether-entrance-context-in-fixes-1311-2026-12-08)
and the separate [demolition overlap](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AREA_DEMOLITION.md#multiplayer-capture-of-2026-12-08-mod-integration).

## Trapped-unit rescue integration (2026-11-27)

Native ownership, layouts, call-only entries and the removable Fixes mounted-Keep correction are documented in [src/TrappedUnitRescue/UpdateToNewDLL.md](src/TrappedUnitRescue/UpdateToNewDLL.md). The rescue consumer uses APIShared.UnitRelocationService at19BA40; the separate mounted correction calls the audited two-argument187110 helper. They share one default-enabled Host option under the Host master, with SP/editor-only activation. Production integration tests are pending; earlier prototype passes are historical evidence.

## Building pause state and presentation (2026-11-15)

The normal-click decision reads `GamePlayerResources.r_BuildingSleep` through the
public Extender player-resource API, using the selected building's validated owner
and type. Its fixed byte[91] layout is independent of `STRUCT_MAX`. No new raw RVA
or native hook is introduced. On an Extender update verify the installed fixed
buffer's length/layout against the owner/type table consumed by the native toggle
and periodic synchronizer; see the hash-bound [menu/table audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/BUILDING_PAUSE_UI.md).

The managed UI contract validates the original instance bool `addChimpActions`
signature `(EngineInterface.PlayState, ref string, ref string, bool)` and exactly
one Int16 `PlayState.building_type_sleeping` read. A permanent `SafeIlHook` wraps
that read with the effective selected-building state, preserving the source
snapshot and Vanilla's text/button branches. Missing/ambiguous reads reject
installation; disabled or unresolved callbacks return the original value.
SP/MP command selection must never depend on this incomplete UI field.

## AI emergency demolition boundary (2026-11-14)

- Owner: `src/AI/Economy/AIEmergencyDemolitionHook.cs`, its native contract and dispatch; existing `EnableMod` / `PreventEmergencyDemolition` setting. The enclosing `0x2F454` strategy comparison is not a valid demolition-only target: it also gates emergency flags/countdowns, stance, resource help and category-9 nervous messages. Remove that old consumer hook rather than preserving it alongside the new owner.
- Reference DLL SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Target RVA `0x2D810`, function length `474`, body SHA-256 `6FBDAFBC168BFF73765A2AFF122FA45EB2EFE2863D01EF20745E13F9DAFB451E`. Native ABI: `void(void* manager, int playerId, int category, byte specialFlag)`; RCX is unused by the original, EDX/R8D/R9B carry the remaining arguments. No consumed return value.
- Unique executable-section entry pattern: `40 55 56 57 41 56 48 83 EC 28 41 8B F8 BE 01 00 00 00 44 8B 05 ?? ?? ?? ?? 41 0F B6 E9 44 8B F2 44 3B C6`. Validate the known reference before trying the executable-section pattern fallback. A pattern hit is an entry candidate, not proof of unchanged side effects or ABI; require the complete normalized body contracts below before enabling prevention on another DLL.
- Semantic fallback validates all 474 helper bytes, resolves its two calls and validates all 1320 refund bytes and 257 deletion bytes. SHA-256 after normalization: helper `F15F3620CBBA68665EE5182F1E25D9A0C6B71BFCBFD61EC7044426C8B46893EF`, refund `0C066A62D8BC81DC382611174CE7B722B5CBCE859940D953037E49A21082B40F`, deletion `D7B7AF51784EFC3DCC7B392BBD29FBE55705765638E4C27C0ECA15705A61E8F7`. Normalization zeroes only decoded RIP-relative memory displacements and direct call/branch displacements whose destinations lie outside the respective body. Internal branches, selectors, field offsets, argument values and the refund percentage stay pinned; malformed or crossing instruction boundaries reject the body.
- An unknown DLL additionally requires exactly six direct calls at offsets `0x496`, `0x4A7`, `0x536`, `0x54A`, `0x55E`, `0x589` from a common caller start, no tail branch to the entry and no incoming direct branch inside the six-byte hook span. Its complete 1520-byte strategy caller must have normalized SHA-256 `2E9D1B6B3F1715D69E6CB33E9FCA5AE8CCB9233984C00491BC48060A2AEE5784` under the same rules. The known hash binds the separately audited caller/edge inventory; it still receives body/callee validation. The entry pattern alone never authorizes another caller layout.
- `.pdata` independently identifies the entry. Use NativeX64 `Indirect` only, exactly six displaced bytes `40 55 56 57 41 56` (`push rbp; push rsi; push rdi; push r14`), continuation `0x2D816` at `sub rsp,0x28`. Disable FollowCalls/FollowJumps; refuse chaining. Validate the real backend scheme, displaced size, `FF 25` patch, pointer slot, hook destination and continuation before publication. Decode the trampoline and require the four pushes in that register order followed by a jump to `target+6`; relocation may omit the redundant `40` REX prefix on `push rbp`, so trampoline byte identity is not required. The audited executable direct-edge inventory has no entry into the first 18 bytes' interior; re-audit incoming direct and indirect control flow on an update rather than relying only on the entry pattern.
- Six caller sites in `0x2F080`: `0x2F516`, `0x2F527`, `0x2F5B6`, `0x2F5CA`, `0x2F5DE`, `0x2F609`. They supply the seven demolition-filter categories. Only helper callees are refund `0xC4480` from `0x2D996` (building manager, building ID, owner, 50) and deletion `0xC4290` from `0x2D9A4`. These are semantic validation evidence, not extra runtime hooks or callable addresses.
- Active prevention skips the complete helper, including refund; inactive/error paths forward the original once with unchanged arguments. The published hook stays installed until process exit. An occupied/incompatible entry, failed span/backend check, unknown body or unsupported DLL disables this feature with a timestamped diagnostic and retains Vanilla; independent economy protections continue.
- Update checks: re-prove all callers, category/flag meanings, full helper side effects, refund-before-delete ordering and untouched surrounding strategy/message flow. Audit: [AI_EMERGENCY_DEMOLITION.md](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/AI_EMERGENCY_DEMOLITION.md). Fixture/build/live results must be reported separately; this contract does not claim that they have already passed.

## Managed local Coop restart validation (2026-11-13)

The AI guards mirror Vanilla `FRONT_Multiplayer.StartSkirmishGame`: a member is human
when its human flag is set, or when the current Coop context maps it to player 1.
Vanilla's restart constructor can recreate the Steam host without its human flag;
it also leaves the new lobby's Coop coordinates and `coopTrailGame` at defaults.
The shared classifier receives the existing static `FRONT_Multiplayer.coopGame`
explicitly and never changes roster entries, mappings or flags.

Local AI previews use public static `FrontendMenus.CurrentSelectedTrail` (Vanilla
frontend pages 21–24 correspond to native Coop trails 1–4) and private instance
Int32 `FRONT_Multiplayer.selectedCoopMissionID` (already zero-based). The private
field is read through cached, required reflection with an Int32 check; no publicized
direct access or reconstructed-lobby fallback is used. Invalid identities block
the preview. Recheck both member signatures, the page mapping and the Vanilla
start/restart writer chain on a game update. This adds no native hook or RVA access.

## Pitch and moat lines (2026-11-13)

The local input, whole-line authenticated Chores in all modes, pitch lookup/payment
model, native moat execution/path refresh and preservation scopes are documented in
[PitchMoatLines.Native.md](docs/PitchMoatLines.Native.md).
Keep these contracts independent of the adjacent MoatTerrain restoration hook.

## Engine presentation bridge (2026-10-23)

The private VanillaPerformance bridge uses managed `EngineInterface.run` and
`SaveSaveGame` IL, the existing `threadLock`, and public managed/PInvoke methods.
No new native hook, address, structure layout or APIShared signature. Validate
both wrapper signatures, unique Monitor/finally scopes, gate field identity,
buffer/native/publication order and the save call before activation. Unknown
anchors retain the incoming IL and disable this optimization. Other transpilers,
including PerfProbe, retain labels and exception blocks. Recheck these contracts
and the production Harmony fixtures after a game update.

The underlying GetMeritData/SetAchValues/save behavior was audited against
native hash `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`;
see [ENGINE_PRESENTATION_BRIDGE.md](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/ENGINE_PRESENTATION_BRIDGE.md).

## Minimap refresh throttle V13

- The host setting `EnableMinimapRefreshThrottle` requests a 100 ms interval from APIShared `RadarPresentation`. APIShared owns the entry at `0xF5A40` and verifies the caller at `0x86B9B`.
- MapPings consumes the uploaded radar projection from the same API. A missing capability reports `VANILLA_PERF_MINIMAP_THROTTLE_UNAVAILABLE` or `PING_RADAR_UNAVAILABLE`.
- After an update, verify the shared service and the minimap transform acceptance scenario. [Native ABI and buffer lifetime audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/RADAR_PASS_F5A40.md)

## Tribe member lookup V14 (2026-11-02)

- Owner: `src/VanillaPerformance/TribeMemberLookupCode.cs` (machine code) and `TribeMemberLookupOptimization.cs` (installation), enabled with `VanillaPerformanceOptimizationsActive`.
- Reference: hash `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, RVA `0x119F90` ("unit id of the i-th tribe member"), body `0x8C` bytes with SHA-256 `CD5DAE0B455BA6CBFC20D0193849591A8250C710C8B77BBDCFFF6908FBD1544F` (shared constant with `TribeFloodMembership`). `X64InlineHook` at the entry with exactly 18 displaced bytes: `mov [rsp+8],rbx; movsxd rax,edx; xor r9d,r9d; imul rdx,rax,0x688` (no RIP-relative operand, no branch of the body into `0x119F91..0x119FA1`); absolute-indirect jump and padding validated after commit; exclusive `NativeSiteRegistry` span.
- Contract: `rcx` tribe manager, `edx` tribe id, `r8d` ordinal; 0 unless `(short)tribe+0x40 == 2` and `0 <= i < (short)tribe+0x5C`; otherwise `word*16+bit` of the i-th set bit of the 625 words at `+0x60`, else 0. The stub writes only `rax, rdx, r9, r10, r11` (a subset of the original's) and keeps `r8` as the original does. Disabled: the displaced instructions and the original body run.
- Fallback: none (hash- and body-bound). A different hash, body or an occupied entry leaves Vanilla unchanged and logs `VANILLA_PERF_TRIBE_MEMBER_LOOKUP_UNAVAILABLE`.
- Tests: `tests/TribeMemberLookup.Tests` copies the installed body into executable memory (it is position independent) and compares Vanilla's copy with a copy hooked through the real `X64InlineHook` backend, flag on and off, on random and edge-case tribe records; registers `r8`/`rbx` are checked.
- Update checks: re-audit `0x119F90` and its callers (stride `0x688`, kind `+0x40`, count `+0x5C`, words `+0x60`, 625 words), the displaced span and incoming branches; re-run the machine test against the new DLL.

## AI keep-range probe allocation (2026-10-05)

The 18:51 startup failed before the actual EEF90 hook: the copied-entry probe
used heap storage, and RedBird could not reserve a 64-KiB executable slab within
its target-relative allocation window around that copy. This is not evidence
of exhaustion near the real native target or of a general RAM shortage.
The probe now uses the installed public `NativeMemoryManager.AllocateStub(target,
capacity)` and `WriteStub` APIs, with the complete scan window initialized.
Storage belongs to RedBird's process-lifetime slab allocator and must not be
passed to FreeHGlobal/VirtualFree. Only the private nonexecuted probe detour is
disposed; the published game hook remains permanent. Probe and game hook share
an explicitly Indirect-only NativeX64 backend. Existing full-function, 10-byte
displacement, pointer-slot and continuation checks still apply before/after enable.
On updates recheck the public allocation/write signatures, slab ownership and
near-range behavior against the installed RedBird implementation, not just its
assembly version. Tests cover allocation failure, initialized scan padding,
private rollback and actual trampoline execution. A corrected in-game startup
and Baibars 400x400 acceptance are still pending.

**2026-11-17: live probe removed.** The copied-entry probe ran at every start and
added no protection beyond the exact RedBird 1.5.0.0 pin in `ValidateFunction`,
`ValidateDetour` on the candidate before `Enable()` (Indirect/10, trampoline and
continuation) and on the patch after it. The same probe pattern disabled Spectator
and ExtraFeatures hooks on unlucky starts. `tests/AIKeepRange.Tests` keeps the
offline backend contract on the real prologue with actual trampoline execution;
`Test-AIKeepRangePreflight.ps1` rejects a reintroduced live probe.

Reference: `CrusaderDE.dll` SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. This health-bar feature is bound to the hash because it reads fixed native unit/building layouts and depends on render control flow. An unknown DLL must fail closed before any hook is installed.

| Feature target | Reference RVA / image-base offset | Signature or derivation | Validation and failure |
| --- | --- | --- | --- |
| Building render helper, first path | Hook `0x489C4`, 17-byte span, return `0x489D5`, health path `0x489F5` | `83 3D 0D D5 61 03 10 75 08 3B 3D C1 F9 79 06 74 20`; gameplay mode 16, then selected building ID | Exact snapshot and live bytes, full decoded instruction lengths and branch targets, RedBird displacement, generated stub and committed hook; failure rolls back candidate |
| Building render helper, second path | Hook `0x4F9B4`, 17-byte span, return `0x4F9C5`, health path `0x4F9E4` | `83 3D 1D 65 61 03 10 75 08 3B 35 D1 89 79 06 74 1F`; same gates with another building loop | Same fail-closed checks |
| Unit render packet helper | Hook `0x1A1945`, 24-byte span, return `0x1A195D`, bar calculation continuation `0x1A1971`, alternate branch `0x1A1B96` | `66 39 B4 2F 8C 8A 7E 06 75 22 40 38 B4 2F B4 8E 7E 06 0F 84 39 02 00 00`; hover/selection gate before health-bar sprite calculation | Same fail-closed checks |
| Building HP | Current `0x64CCD18`, max `0x64CCD1A` plus renderer's register pair (`rbx+r13` or `rdi+rdx`) | Native building manager, stride `0x32C`, `GameBuilding` fields `r_CurrentHealth` at `0x10C` (signed 16) and `r_MaxHealth` at `0x10E` (unsigned 16); Game-IDs are 1-based | Only `0 < current < max` bypasses selection. No layout fallback for unknown hashes. |
| Unit HP | Current `0x67E8E20`, max `0x67E8E24` plus `rdi+rbp` | Native unit manager, stride `0x490`, `GameUnit` fields `r_CurrentHealth` at `0x3C4` and `r_MaxHealth` at `0x3C8` (both unsigned 32); renderer already holds the unit slot offset | Only `0 < current < max` bypasses selection. No layout fallback for unknown hashes. |
| Cached unit bar sprite | `0x67E8A90` plus `rdi+rbp` | `GameUnit.r_HealthBarBlocks` at `0x34`; damage/heal paths update it from health percentage. The unit renderer writes it into the type-51 supplemental packet; managed `GameMap.processTestMap` reads its `hpsFrame` word at byte offset `0x14`. | Existing Vanilla calculation remains in charge; this feature does not write this field. |
| Unit type exclusion | `0x67E8AE6` plus `rdi+rbp` | `GameUnit.r_UnitChimp` at `0x8A`; the installed `eChimps` enum assigns crow/seagull `48/49`, ghost `54`, chicken/mother/child `62..64`, and burning animals `68/69`. | These eight cosmetic types never bypass the selection gate. The mod also requires cached health-bar blocks below ten, so a visually full unit bar cannot be made persistent. |

The native hash and three PE-section instruction signatures are checked before installation. The live bytes must still be identical. The building stubs execute Vanilla's gameplay-mode comparison and branch before the added HP gate. At the first map tick the runtime checks the installed Script Extender structure sizes, field offsets and first array-element addresses against the image-base formulas, then logs plausible Unit/Building HP samples. Alt+H stays disabled if this check fails. A prior hook overlapping one of these sites is a conflict: a pattern match elsewhere would not make the overlapping control flow safe, so no fallback hook is installed. On a future native build, re-audit both renderer functions, every listed field and register formula, visibility gates, incoming edges, displaced instructions, RedBird backend and all continuation targets before updating the reference hash. The feature logs the error with a timestamp and leaves Vanilla active on any mismatch.

This feature has no pattern fallback because the native unit/building layouts, renderer register formulas and control-flow continuations are bound to the audited hash. An unknown or overlapping native build disables this feature alone; other Bugfixes and QoL features continue.

## Optional poleturner/tanner workshop idle delay

Reference native SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
`EnableWorkshopIdleDelayFix` is a shared host setting, default/reset false. It changes only the idle-animation exit after the native positive-fear helper has returned zero. The native material selection, accessibility, routing, consumption and output routines remain authoritative.

| Native reference | Signature / derivation and contract |
| --- | --- |
| Poleturner update `0x13AAD0`; inline `0x13AC85`, continuation `0x13AC96`, exit `0x13BDAF` | `85 FF 0F 84 22 11 00 00 42 0F B7 84 23 D8 09 00 00`: test edi; je exit; movzx eax,[rbx+r12+9D8]. Full displacement 17 bytes. |
| Tanner update `0x13E0B0`; inline `0x13E39F`, continuation `0x13E3B0`, exit `0x13E6C2` | `85 ED 0F 84 1B 03 00 00 42 0F B7 84 23 D8 09 00 00`: test ebp; je exit; same movzx. Full displacement 17 bytes. |
| Pause entry `0x191070`, pause execution `0x185430`, animation helper `0x19B9D0` | Active entertainment can reuse AI state 1. The helper is called before both inline sites; work mode at manager-relative unit offset `0x956` equal to 1 must veto the bypass even when the helper returned zero. |
| Stockpile query `0xB9280`, resource-to-building lookup `0xBFD30`, table `0x2E76D0` | For `eGoods.STORED_WOOD_PLANKS`: reverse IDs from allocated-1 through 1; alive IsAlive, type STRUCT_GOODS_YARD, same signed-short owner, signed dword wood >= 1. No reachability check in this query. |
| Cow query `0x18B470`, distance helper `0x79C0`, scratch result `0x34A9F50` | Ascending IDs 1 through allocated-1; alive IsAlive, low short at `0x8F8` zero, same signed-short owner, CHIMP_TYPE_COW, AI state zero. Distance uses the scratch result at +12: max(abs(dx),abs(dy)) < 10000. The stub only checks existence and never calls/writes this scratch result. |
| Unit manager `0x67E8400` | Native next-ID bound at +0; stride 0x490; record origin manager+0x65C+gameId*stride. r12 is the manager, rbx is gameId*stride at both sites. Capacity 10000 including reserved slot zero. |
| Building manager `0x64CCBB0` | Native next-ID bound at +0x50; stride 0x32C; record origin manager+0x5C+gameId*stride. Capacity 4000 including reserved slot zero. |

Unit manager-relative fields read: alive 0x6E4; type 0x6E6; signed-short owner 0x6EE (native combines the Extender's owner byte and next byte); signed-short tile X/Y 0x71C/0x71E; low-short cow exclusion 0x8F8; AI state 0x918; work mode 0x956; workshop ID 0x990; workshop global ID 0x9C0; original animation variant 0x9D8 (the interop name r_TicksSinceRestPulse is reused by this native worker path).
Building fields: alive 0x12C, type 0x12E, owner 0x132, global ID 0x134; resource dword at 0x17C+4*eGoods (wood 0x184, hides 0x190). Hides are compared as signed >0, matching the tanner update.

Resolution first validates the reference RVA and then tries a unique executable-section signature if it differs. A relocated signature is rejected because register formulas, exits and fixed data roots have no independently proven migration contract. An overlapping hook therefore cannot be bypassed by hooking a lookalike. All these fixed-layout accesses remain hash-bound; unknown hashes disable only this feature. Successful resolutions are timestamped Info messages; failures are timestamped Error messages.

Both complete native update functions and semantic xrefs contain no incoming edges into the 17-byte interiors. Originals and continuations are checked against the installed PE. The installed X64InlineHook backend is probed without Generate/Enable before installation; its minimum 14-byte decode rounds to 17. Generated stubs are assembled and decoded before commit; callbacks validate the displaced instructions and branch destinations. After commit the actual handles, targets and displacements are checked before publication.

The stub saves RFLAGS, RAX, RCX, RDX, R8-R11; RBX/R12 and the completion register EDI/EBP stay untouched. No managed calls, SIMD instructions or Context wrapper occur. Both paths restore the stack/registers/flags before replaying Vanilla. Ready replays TEST and MOVZX and omits only JE; disabled/not-ready replays all three. The next CMP overwrites TEST flags as in Vanilla. No executable bytes are changed after publication: one aligned Volatile.Write changes the data gate. Static runtime roots retain the transaction and its allocation for process lifetime. Only unpublished, disabled initialization candidates may roll back.

Runtime validates installed interop sizes and field offsets and logs manager allocation samples at the first game tick. Existing Extender worker events occur after material selection or on state writes and cannot correct this idle exit. Local Fixes has no hook at these sites; the existing building-level tanner fade fix owns a separate function at 0xB10D0.

Automated tests execute the emitted stub in private buffers, check both paths, both resource sources, signed bounds, pauses, invalid/recycled workshops, registers, TEST flags and read-only game memory. They also decode the same installed X64InlineHook backend and compare unique signatures with the canonical DLL. In-game first arrival, return from a fear-factor break and host/client synchronization remain manual acceptance tests.

## AI melee raid retarget fix and the shared observer

The current raid consumer registers with APIShared's read-only `MeleeAttackPointEvents`. APIShared owns `[0x11FFA7,0x11FFB8)`, the live `0x123090` call and the actual command invocation boundary. The observer validates the audited image and the effective native order before supplying a result. Historical native and backend evidence for this range remains in the sections below.

BugfixesAndQoL checks the configured host feature, gameplay session, raid storage role and group Global-ID, current target Global-ID and melee composition. Command 9 is the actionable path. A failed native search for the exact order queues a retry for a simulation tick. A missing, ambiguous or unmatched result leaves the current order in place. While issuing a replacement, the same session, raid group and building identities must match exactly one effective command. Disable and mission retirement clear pending retries and rejections, and invalidate a retry already in progress. No local native observation hook or raw attack scratch reads remain in this consumer.

The raid candidate list, original rank/tie policy, four-attack per-tick retry cap and 300-tick rejection were carried forward. The current raw access and layout inventory in the historical section still applies to those fields and tables. Shared native execution tests belong to APIShared. The consumer build tests the actual runtime against the selected APIShared assembly and the installed Extender layout.

In real multiplayer, the optional Raid agreement requires a ready consumer and the common repair boundaries on every peer. Repair start clears pending local evidence and fences Raid retries until native repair completes.

The BugfixesAndQoL manifest and BepInEx dependency both require APIShared 0.79.6, the first version on this branch to expose the observer.

## AI Engage Units building retargeting

The feature applies to the final siege phase and the live SiegeShock storage group. It defaults on in supported play modes, including an editor simulation if the same native siege state is present. Multiplayer requires the peers to agree that the matching native and transport features are available. The native command counter and sender in 0x23990 are local. The admitted host validates the original local Chore receipt, then its authenticated stable Chore publishes the failed target on all peers, including the host. Each peer uses the rejection at native selection after the shared receipt. A later host migration does not transfer the original admission authority.

The semantic target ledger is bounded and versioned. For a single-player save, a settled unique failure for the same cached target is saved even if the next selector has not run yet. Multiplayer persists only common rejections. Save and resync verify group and building identities and the native failure tick. Raw restore applies saved evidence before the first native selection. Multiplayer repair drops unpublished local evidence, imports the host's common ledger and rejects reports from before the repair cutoff.

The host defers publication within the evidence lifetime if Unity cannot queue the callback or the transport explicitly rejects submission before native enqueue. An ambiguous transmission failure is reported once through the normal log limiter and is not resubmitted. Before the final multiplayer roster is bound, incoming reports cannot modify the restored target ledger. Vanilla discards its pending Chore queue on save load. An original attack or a multiplayer failure report that had not executed before the save does not supply shared rejection evidence on restore.

The audited image is FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. The native entry at 0x30E90 binds only a queued Chore 36 with the exact tribe, target, queue sequence and scheduled tick written by the original. The shared effective-order observer must attest to one matching result and find no melee attack point. Multiple matching originals in the same Chore are ambiguous. A missing or unknown result leaves selection unchanged. The group identity includes its owner, Global-ID, siege attempt and victim.

A rejection is applied during a later native producer call. The branch at 0x30F0C can bypass the still-valid cached-target return for the rejected exact building. The filters at 0x2C673 and 0x2C7A0 use the original return addresses 0x30F63 and 0x30F7F to restrict suppression to the current phase-6 selector call. The scope exists only while the producer's original runs. Native ordering, random draws, staging and command submission remain in the original functions. At most eight targets per group are retained for up to 600 map ticks. Live building identity, ownership, health and fire state are rechecked before applying a rejection.

On an update, audit the full producer, both native candidate loops and their call sites, queue layout and Chore 36's payload before updating the bound image. Keep the partial-publication fallback dormant and check all live spans for competing patches. The known Fixes Engage preference modifies unit-task generation, which is separate from the four building-selector sites. Phase 4 and 5 group wall fallback is a separate native path.

In the isolated live comparison, the native fast path kept the blocked farm in the target cache for the next review at tick 122108. With the fix, the same group and siege attempt submitted a native Chore for 1809/1381538 on that review while the same farm remained alive with health 99 and no fire. The new target yielded an attack point and three successful native movement returns. See the testmod's TESTING-ENGAGE.md for the separate Vanilla and fixed scenarios.

## AI Engage Units wall fallback

In native siege phases 4 and 5, a zero return from the actual 0x111AF0 call for a SiegeShock member can start one fallback move. The 14-byte relay at 0x122DEA preserves the original call and its result. APIShared's strategic dispatch observation at 0x122B40 scopes the work and limits it to four effective route attempts per original group pass. The fallback preserves native wall scoring and reservations, checks the current wall owner and reachable stand, and uses the real effective movement broker. The exact requested and published destination and the packed route endpoint must agree before the wall target is committed.

This path uses a read-only proof of an ordinary straight ground route through the effective direction masks and path policies. The proof keeps the extra movement call on the audited straight route path instead of allowing a speculative global reconstruction. The move observer restores its native journal if the effective route is refused. Direct native callsites and layouts to audit after a game update are documented in the matching AI_ENGAGE_TARGET_SELECTION baseline. Multiplayer uses the same native dispatch on both peers under the wall feature agreement and stays inactive during repair.

## AI melee raid retarget fix (1.0.174 integration)

Owner: `AiRaidRetargetFixRuntime`, default-on synchronized host setting `EnableAiRaidRetargetFix`. The main switch AND this setting control every simulation participant, never only the host. Ordinary `[SyncHostOnly]` registration, reflection-based host presets and the existing settings-change callback are used. Reset restores true. UI resides in the existing host AI section; German/English strings and the established English fallback in all other locales are included.

The complete Vanilla feature audit, backend inspection and acceptance logs are retained in `../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/RAID_RETARGET.md`, `../.inspect/RaidRetargetEvaluation/NativeSearchAudit.txt`, `CommandDisassembly.txt`, `InstalledX64InlineHook.txt` and the retained testmod `UpdateToNewDLL.md`. Reference SHA-256 is `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Unknown native hashes fail closed for this feature alone. Minimum Extender remains 2.10.4: the used public role, path-context and attack APIs exist at that tag; installed 2.12.0 signatures and interop visibility are checked by `Test-AiRaidApiContracts.ps1`. No new private Assembly-CSharp access is introduced.

### Native address and layout inventory

| Reference RVA / offset | Meaning and derivation | Validation / fallback |
| --- | --- | --- |
| `0x29190`, `0x2C620`, `0x3E200` | Candidate collection, type-priority selection, six raid roles | Full retained Vanilla audit; hash-bound semantics; no distance preference introduced |
| `0x11E960` | Native building-command entry for commands 9/36/38 | Extender owns entry/events; no competing detour |
| `[0x11FFA7,0x11FFB8)` | CALL `0x123090`, CMP first building field, JE `0x121B20` | Exact 17 bytes, full function direct edges and retained Xrefs, installed backend displacement and both continuations; no unsafe signature fallback |
| `0xDA020`, `0x123090` | Builder and candidate filter | Integrated FriendlyMoatMovement owns its existing function detours; observer calls live filter exactly once |
| `0x60AD660`, `+0x1B344`, `0x60C89A8` | Public path context, 500 12-byte records, first building field | Context identity matches native callback and command frames. Standfield zero alone terminates; stale tail ignored |
| `0x379E38C`, `0x379E454`, `0x583C` | Candidate list, count, player resource stride | Matches public resource pointer plus `0x35BC`/`0x3684`; Extender pointer bias is -`0x5C`; count 1..100 and address equality required |
| `0x379D9A4` | Shared target-player scratch value | Must match captured enemy; mismatch aborts without clearing stored order |
| `0x856A6D2` | Priority-table selector | Hash-bound validated fixed layout; three values only |
| `0x2C7F80`, `0x2C7EC0`, `0x2C7E00` | Three Vanilla priority tables (47 entries) | Read-only, original rank/candidate ordering; no priority or proximity changes |
| Tribe-relative `0x622` / `0x626` | Stored building ID / Global-ID | Write only after finished Vanilla call, matched group and target identities, and proven negative results; never clear on uncertain candidates |
| `GamePlayerResources +0x2B78/+0x390C` | Retarget / remaining counters | Existing audit/layout validation only; never modified |

Fixed fields/tables cannot be migrated using a code signature alone. Reference hash and explicit interop sizes/offsets remain mandatory; after a native update repeat the complete selector/order/filter/writer/backend audit, not only a byte-pattern match. Live and snapshot bytes at the observer reject overlapping hooks. The installed RedBird implementation decodes a minimum 14 bytes into exactly 17 here; post-commit handle, address and displacement are checked before publication. EDI/R14D carry 1-based tribe/building IDs. The custom emitter preserves volatile GPRs, XMM0..5, flags and native stack alignment; original CMP recomputes the JE condition. No ContextHook flag wrapper is used. Canonical local Fixes and Script Extender have no conflicting hook at this span.

### Runtime and safe correction contract

The native hook only observes. One common evaluator uses its final live search result to control the existing bounded correction. Exactly one associated completion must match session/epoch, command frame/sequence, thread, context, player/role, Tribe-ID/Global-ID and Building-ID/Global-ID; decision/Post snapshots must agree. Identical scratch content is allowed only with that proof. Fresh empty lists or a first building field zero reject the target. The first usable cardinal stand/target-building pair accepts it; invalid, missing or contradictory evidence preserves Vanilla and stops further replacement commands.

All eight players and six currently proven raid roles are identified through role storage, not fixed Tribe IDs. Replaced roles discard rejection/retry state. Suitable melee plus ignored archers are eligible; building-capable siege and unknown compositions stay under Vanilla control. Commands 36/38 and roles' additional movement branches receive no new correction. Building identities always include Global-ID. Rejections expire after 300 ticks; ordered replacement candidates are bounded by 100 and four actual commands per group per tick. Missing candidates, unexpected target-player scratch data or zero count after a live selected target preserve the order. Reachable granaries remain valid.

`processAiRaidRetargetFixRuntime`, subscriptions, observer transaction/handle/delegate/receiver and logger stay rooted for process lifetime. The durable Extender `GameTimeManagerAPI.OnTick` publisher survives startup cleanup. `Shared.GameplaySessionLifecycle` delegates mode/start/end detection to APIShared; only successful gameplay sessions are active, editors excluded. `GameplaySessionStartedContext.IsReplay` means cached notification delivery, not a gameplay replay, and must not block this persistent feature. No custom mode polling or host-only simulation execution is added. Disable/map end invalidates epoch and clears pending frames/retries/rejections, without removing any published hook. Reenable waits for a fresh Vanilla attack. Initialization failure disables only this feature; only unpublished subscription/hook candidates may roll back.

Logging is limited to actual hook/readiness, one durable tick/search confirmation, the first successful replacement per session, once-per-reason validation warnings and one session-end counter summary. Repeated warnings are counted, normal attacks produce no lines. No damage/deletion/movement/manual-control subscriber remains.

### Proof and remaining acceptance

Standalone 0.1.1 acceptance on 2026-10-01 includes the granary -> freshly empty armoury -> valid church -> damage/deletion chain and later 12/12 successful retries with 68 matched original searches (56 positive, 12 negative). Final logs cover role 0 for all eight players, not other roles or special compositions. These prove the transferred algorithm, not the new mainmod integration or multiplayer.

Canonical regression sources now reside in `tests/AiRaidRetarget.Tests` and compile the actual mainmod evaluator, observer, evidence and runtime. Coverage includes sentinel/rest values, first-field gate, 500 limit, identical fresh lists, absent marker/hook, contradictory snapshots, identities, nested commands, installed assembler/backend and both gate paths; activation/editor/cached notification/disable/reenable/map end are exercised on the actual runtime with an isolated lifecycle publisher stub. Build runs these and all prior mainmod build gates. Host setting classification/default/reset/preset routing and APIShared synchronization remain under the existing shared host-setting contract. Real host/client acceptance is still required.

After successful mainmod installation, `Archive-RaidTestmod.ps1` verifies installed DLL/version and moves the exact former installed `RaidRetargetDiagnostic_Serp` folder to the retained workspace archive, so no second hook instance can load. Its source build driver is retired; source/audits/logs remain available. Verify in game the mainmod readiness and an autonomous replacement chain, disabled option, and a real host/client game before claiming integration runtime/MP coverage.

### Completed integration checks (2026-10-01)

The own build.bat completed successfully for 1.0.174 after fixing Windows PowerShell-specific verification-script loading/hash compatibility; runtime correction code did not change during those fixes. Full prior mainmod build regressions, full shared host/client preset/routing/mode tests and the new raid tests passed. New raid coverage: 1,945 evaluator assertions, 89 evidence/native-emitter/backend assertions and 13 actual runtime activation/lifecycle/log-throttling assertions. A synthetic 34,001-operation logging stream produced 440 bytes (not a real gameplay-duration measurement). A method-body comparison confirms all 14 transferred native-access/eligibility/identity/replacement methods unchanged; evaluator/evidence differ only in namespace and observer validation/emission are identical. Canonical Fixes source commit checked: a47b2a4c897a85dd4b8b57d2653291def44f0d78.

Post-install verification: all 48 local packaged files match installed files by SHA-256, installed assembly is 1.0.174.0, both manifests are 1.0.174, and the compiled setting has SyncHostOnly. Source/project/plugin/assembly versions agree; 1.0.173 remains only in historical changelog entries. There was already no active standalone RaidRetargetDiagnostic DLL in the installed plugin tree, so the archive step correctly performed no move. Reference sources/local test package/logs remain retained and the old installation driver is retired. Build evidence: .inspect/RaidRetargetEvaluation/MainmodBuild-1.0.174-attempt3.log and .release-output/local/BugfixesAndQoL/latest.provenance.json. The known dependency-unification build warning remains; there were no compiler errors.

Actual mainmod startup, autonomous raid replacement, disabled option and a real host/client game remain pending user gameplay acceptance. Existing standalone game logs are not presented as evidence for these integration tests.

### Managed raid hardening (2026-10-02, version unchanged)

The installed Native SHA-256, complete raid/order/filter audit and observer emission/span remain unchanged. Public EventHookBase.SkipOriginalFunction was checked in the installed Extender and in the existing minimum tag 2.10.4. Its command wrapper emits no Post if final Pre.SkipOriginalFunction is true. Frames now retain the live Pre event; the native search/Post consumers discard skipped top frames before association. New Pre never prunes a temporarily skipped outer publisher frame. Invalid Tribe IDs still produce a neutral barrier with no candidate/context read, so their Post cannot consume an outer command. Unproved/mismatching completion remains unknown and cannot trigger a correction. Original filter/search/register contracts and replacement priorities are untouched.

APIShared cached start delivery may happen during registration. OnSessionStarted now requires initialized AND the activation gates. CompleteInitialization roots subscriptions and publishes initialized/active together under the command lock, applying the already delivered session and the latest requested setting. Initialization failure clears logical state under that lock; the published native observer is never disposed. Native event callbacks recheck active after acquiring the lock, and callback error/frame/warning state is serialized there too.

Expired building rejections are purged at intervals of 200 simulation ticks, with an interval check that also handles skipped tick values. Empty rejection group maps are removed. The exact rejection duration remains 300 ticks and lookup checks expiry independently of cleanup. Map change/disable/backward tick resets the schedule and cached identities. This is managed bookkeeping; it does not change native commands or fields.

HardeningTests compiles the actual mainmod source: 35 assertions cover cached start before publication, failed registration, disabled-at-commit, canceled nested calls including identical parameters, an outer Pre later restored by another subscriber, invalid-ID neutral barriers, missing Post across ticks, independent sequences, exact expiry/recycled identities/player-role identity, an eight-player/six-role 20,000-tick event stream, backward ticks and genuinely blocked callback threads released after logical disable. These supplement the 2,047 existing raid assertions; they do not establish new gameplay/MP coverage. Version 1.0.174 and README are unchanged.
### Hardening verification completed (2026-10-02)

All 2,082 raid assertions (2,047 existing plus 35 managed hardening checks) and the complete mainmod build regression suite passed. Runtime/API/JSON/lifecycle/permanent-hook/Fixes/MoatMove/XAML/version/diff/CRLF gates passed before the own build.bat was run once with the game stopped. No native-access, eligibility, identity or replacement algorithm was changed: comparison of all 14 relevant method bodies against the pre-hardening source is identical. Native observer/backend hashes and the validated 17-byte span remain unchanged.

Build and installation succeeded with the known dependency-unification warning and no compiler errors. All 48 package files match the installation by SHA-256; installed assembly is 1.0.174.0 and the compiled EnableAiRaidRetargetFix property retains SyncHostOnly. Installed DLL SHA-256: 0CCF91D597E287CA5512FD7D7EAE59A123113ABAEA920182AC2DE65D6FB6377A. No active standalone RaidRetargetDiagnostic DLL is installed. Active version remains 1.0.174; README is unchanged. Evidence: .inspect/RaidRetargetEvaluation/MainmodHardeningBuild-2026-10-02.log and .release-output/local/BugfixesAndQoL/latest.provenance.json. Actual integrated startup/autonomous raid and real host/client gameplay acceptance remain pending; synthetic tests and standalone testmod logs do not establish that runtime evidence.

# AI-only Keep build range (integrated from AIKeepRangeLimitTest)

Integrated feature; BugfixesAndQoL version remains unchanged during integration tests. Host-controlled `EnableMod` and
`RemoveAIKeepRangeLimit` default to true. Both use `[SyncHostOnly]`, APIShared's
`PresetLobbyModSettingsViewModel` and `LobbyModSettingsPresetRegistration`.
No separate transport, session settings copy, engine lock or polling exists.
All peers need the matching BugfixesAndQoL NetworkMode=1 mod. README files are intentionally unchanged.

## Native identity and resolution

Owner: removal of the own/allied Keep distance limit for **all AI callers**.
Canonical CrusaderDE.dll SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Entry RVA `0xEEF90`, length 317 bytes, body SHA-256
`83D062DDDBAFEC9EB33F704FA914609B6761E16DAE351A64F7491319984DF12E`.
Windows x64 ABI: `int64 (void* manager, int32 playerId, uint32 x, uint32 y, int32 range)`.
Zero accepts; one rejects with reason 18. Own Keep uses inclusive max-axis
distance <= range; allied Keeps use integer(range/2). This helper performs no
terrain, occupation, enemy-distance or resource validation. Its coordinate
guard returns zero for out-of-map cells; the caller owns other validity checks.

Resolution requires the audited file hash, the full 40-byte prologue at the
reference RVA and the complete function body. A changed hash or entry stops
validation before any pattern search. Caller and incoming-edge evidence applies
to the audited binary and entry. Error-level timestamped
diagnostics identify validation failures; no global override or alternate hook
is used. Successful resolution reports its method and actual RVA at Info level.

## Detour and ABI contract

Installed RedBird.NativeX64 1.5.0.0 is tested with its actual NativeDetour backend,
not an inline/context hook. Accept only `Indirect`: six patch bytes, rounded to
two five-byte instructions, `[0xEEF90,0xEEF9A)`. These instructions save RBX to
`[rsp+8]` and RBP to `[rsp+16]`; they do not clobber arguments, flags or registers.
The first undisplaced instruction at `0xEEF9A` saves RSI. The trampoline must
contain both unchanged instructions and jump to target+10. No custom register or
flags wrapper is required for this full-function ABI detour.

Validate Scheme, DisplacedByteCount, target, chain depth, trampoline and original
entry before installation; afterwards verify them again plus FF25 entry jump,
pointer slot, hook entry and four NOP padding bytes. Probe the copied entry first.
The full predicate is decoded with Iced and checked for interior branch targets.
The semantic database has calls at `0x7A73A`, `0xEE611` and a function reference
at `0x88F5680`, all to the entry, none to its interior. Placement's `0x783EA` call
is confirmed from actual bytes despite the baseline callgraph coverage gap.
The executable-section raw rel32 candidate scan also rejects any potential
interior edge; it is conservative and does not claim every byte is an instruction.
There is no jump table or indirect entry in this predicate. Preserve this full
audit when updating rather than relying on a prologue-only match.

The original delegate is assigned before enabling the unpublished candidate.
Only an installation failure can dispose that candidate. A published hook, its
delegate, runtime, logger and subscriptions remain rooted until process exit.
Activation changes only the logical integer flag. No runtime Dispose method or
Unity teardown path exists. Central initialization refreshes before prebuilt
castles and after loading; mission end clears the logical flag. Activation follows BugfixesAndQoL EnableMod and RemoveAIKeepRangeLimit; no extra game-mode restriction is introduced.

## Player identity, compatibility and side effects

Use the installed public `GamePlayerManagerAPI.MAX_PLAYERS` (8) and
`IsAIPlayer(int) -> bool`. The API bounds player IDs and tests GetAILord against
SK_NULL. No new Assembly-CSharp member access or publicized reference is used.
Invalid IDs, humans, disabled settings and failed AI classification run the
original exactly once with unchanged arguments. Classification errors turn off
the logical exception and are logged once. Logging cannot suppress or repeat
Vanilla. Successful AI decisions return zero without the distance helper's
rejection/scratch writes; callers' subsequent checks still run.

Caller audit includes ordinary footprint validation `0x77E60`, `0x7A3B0` and
`0xEE320`, AIV construction/prebuild and procedural economy construction
`0x52270 -> 0x6D580 -> 0x77E60`. This deliberately covers more than AIV frames.
Script Extender owns global range provider `0x6AF00`; this mod never changes
`KeepProximityOverride`. ExtraFeatures' global slider continues to affect humans;
AI ignores the resulting distance threshold while this test is enabled.
The inspected Extender and canonical Fixes sources have no competing EEF90 hook.
Soft dependencies order this mod after Fixes and ExtraFeatures when present;
neither is required. A foreign native patch fails full-body validation.

## Validation and pending gameplay acceptance

`Test-AIKeepRangePreflight.ps1` checks runtime JSON/lifecycle/polling, candidate-only mutations,
workspace permanent hooks, host metadata, XAML, all locale keys and CRLF. It runs
the hash/xref audit and tests compiled against the installed RedBird binaries.
The tests execute an actual detour and original trampoline over the audited
prologue with a synthetic continuation, preserving the fifth stack argument.
They cover AI, human, invalid and disabled branches and exact original call counts.
This proves the tested ABI and decision policy, not live native game behavior.
Existing `_inspect/HostClientPresetTests` exercises shared host/preset/trail rules.

Runtime evidence from the former testmod, 2026-10-05: installation at 14:09:28,
AI player 2 bypass at 14:11:28 with native range 70, human player 1 forwarded
at 14:12:35 with range 70, across two singleplayer sessions. No Error/Fatal or
classification failures in that start section. The user confirmed successful
castle construction. This is prior behavior evidence, not an integration test.

Integrated runtime logging: one Info installation line (resolution method, RVA,
Indirect/10), one first-callback Debug marker AI_KEEP_RANGE_CALLBACK, and a single
classification Error that disables the exception until process restart. No
per-cell/player success counters or recurring messages remain. Lifecycle and
settings changes cannot clear a classification fault. Central mission events
still apply before prebuild, after save initialization and at mission end.

RemoveAIKeepRangeLimit defaults/resets to true and uses the existing host-setting
system under Fixes?. It is independent of EnableClientFeatures. Settings changes
refresh this feature once; EnableMod follows the normal ApplySettings path.
The runtime, callback and hook are statically rooted and excluded from the parent
runtime's generic Dispose. No new public API or private Assembly-CSharp access.
The existing Extender/APIShared minimum versions remain unchanged: all required
native/public API dependencies were already referenced by BugfixesAndQoL.

A soft dependency orders initialization after any residual AIKeepRangeLimitTest_Serp.
A loaded-testmod guard rejects only this new feature before native resolution,
leaving unrelated BugfixesAndQoL features active. After verified installation,
remove the old testmod project and its installed plugin folder while the game is
stopped. No old test settings are imported; defaults apply. Analysis artifacts
in _inspect/AIKeepRangeLimit remain. Backend/decision tests now live in
BugfixesAndQoL/tests/AIKeepRange.Tests and are invoked by the main build driver.
They also compile the production runtime with test settings/publishers to check
prebuild/save initialization, mission change, host disable and permanent fault
handling. Existing shared host/client/preset/trail tests remain authoritative
for transport, roles and persistence.

Pending integration gameplay acceptance: Baibars 400x400 at global -1 with the
new checkbox on/off; human fortifications; prebuilt castles, rebuilding,
additional AI construction callers, saves and genuine host/client multiplayer.
Other ExtraFeatures slider values remain untested in game.
Integration validation: the AI-specific preflight and 105 backend/decision
checks passed, plus the production-runtime lifecycle/fault harness. The existing
build driver completed its host/client/preset/trail and other regression suites,
built and installed version 1.0.174 with no errors. Dependency assembly-version
warnings remain in the existing build graph; this feature adds no references.
Installed DLL SHA-256:
DCDD0D1D8EF43453591AF4F0E2AB17204D306BF91EA27315BADA54A5BC89A042.
All 24 DLL/metadata/XAML/locale files matched the local package. With the game
stopped and both absolute paths verified, the former testmod project and installed
AIKeepRangeLimitTest_Serp plugin folder were removed. Analysis artifacts remain.
No integrated in-game tests were performed during this implementation.

## Wild-animal targeting and actual Peace Time (1.0.175)

Reference SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. Owner: VanillaPeaceTimeGameplayPatch. SHCDESE2.13.0/RedBird1.5.0 were verified against installed assemblies and canonical source. APIShared is unchanged. Source review found no overlapping Extender/Fixes hook for the new exclusion entry; the existing fixes soft dependency loads this mod afterwards.

| Target | Reference RVA / signature or derivation | Search/fallback and failure contract |
| --- | --- | --- |
| Wildlife exclusion entry |0x1867A0..0x1867B2; `48 89 5C 24 08 48 63 C2 48 8B D9 4C 69 D8 90 04 00 00`; four instructions5/3/3/7; continuation `4C 03 D9` | Exact reference-hash and live-byte validation; full533-byte function branch audit, no interior Xrefs. Hash-bound because fixed unit layout and species/owner data flow cannot be proved by entry signature alone. No pattern fallback on another hash; roll back complete unpublished peace transaction and log existing feature-failure marker. |
| Peace-only mode read |0x18699A..0x1869A0; `8B 05 F0 E1 3E 08` -> `B8 01 00 00 00 90` | Same hash-bound feature; no interior direct branch; backend BodyByteCount/OverwrittenByteCount6. |
| Shared result, preserved |0x1869A5..0x1869AD; `85 C0 0F 85 E1 FE FF FF`; conditional target0x18688E | Validate before installation and after commit.0x1868DE also enters the shared JNE with classification flags; never replace with unconditional JMP. |
| Actual peace flag |0x38722DC, from RIP-relative CMP at0x186991 and the existing audited36 references | Read-only; this flag alone controls suppression and automatic resumption. |
| Native unit inputs |manager + gameId*0x490, sentinel +0x65C; type +0x6E6, owner byte +0x6EE | Validate against real GameUnit size and named offsets; IDs remain1-based. Symbolic lion/hyena/crocodile eChimps; target owner1..8. No guessed semantics for raw classification byte +0x984. |

The native prefix uses only scratch RAX/flags before the prologue. Original MOVSXD/IMUL and continuation ADD restore Vanilla's data/flag flow. No arguments, nonvolatile registers, stack, SIMD or callback flags are changed. All28 instruction patches and both inline hooks share one transaction; validate actual committed target/spans before publishing the static owner. Published hooks have no teardown. Failure in an unpublished candidate alone may dispose the transaction.

The previous unconditional0x1869A7 patch explains lion/hyena target rejection and lost contact damage outside Peace Time. Target selection0x188A20/0x18E9A0 and contact melee0x187230 share exclusion0x1867A0; retained contact0x195170 rechecks through0x188A20 before damage0x199110. Baseline details and confidence are in current knowledge/VANILLA_PEACE_TIME.md.

Regression tests execute the whole native predicate, historical faulty byte fixture and production guard via the installed RedBird prepared stub:1,520,832 inactive plus1,520,832 active cases, all unit pairs/classes/owners/team/filter combinations in modes0/1/99, owner boundaries and active-to-expired transition. Prepared copied-memory candidates are never enabled; disposal only rolls back unpublished test storage. Mutation tests reject modified entry/shared bytes and incoming branches. Existing generated-patch/timer/start-troop checks remain. In-game acceptance with/without Fixes is still pending; versions were raised at the user's explicit request, not as a claim of completed gameplay validation.

Build/installation verification (2026-10-07): the prescribed elevated build.bat /nopause completed successfully, including all preflight/regression checks and the native execution tests above. Installed AssemblyVersion is 1.0.175.0 and info.json Version is 1.0.175; all 48 package DLL/metadata/resource files match their installed SHA-256. Build log: _inspect/WildlifePeaceTime-1.0.175-build.log. MSB3277 dependency-version warnings remain (Mono.Cecil in the runtime/test references; additional dependency warnings in the existing FriendlyMoatMovement test project); there were no build errors. No in-game acceptance was performed.

### Shared wildlife target rules (1.0.218)

APIShared 0.43.0 owns the target exclusion entry at `0x1867A0`. BugfixesAndQoL
registers rules that protect players from lions, hyenas and crocodiles while the
native Peace Time flag is active. The host-synchronized gameplay option controls
both these rules and the remaining 23 native Peace Time sites in BugfixesAndQoL.
On a new DLL, re-audit the shared entry in APIShared and the remaining QoL sites
against the [native Peace Time baseline](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/VANILLA_PEACE_TIME.md).
The November 2026 single-player runs observed natural predator contact before
and after expiry, with and without Fixes.

## Multiplayer gatehouse admission

APIShared checks the gatehouse capture decision before native multiplayer map loading.
At `0xB7540`, an agreed fallback requires either the intact, logically disabled hook
or the audited Vanilla bytes. The original branch at `0xB7552` must also match.
On the same game hash, Fixes 1.31.1 uses `0xEACC3` (23 bytes) and `0xEAD8C` (30 bytes)
for departure and target search. Both refer to its shared native player flags.
The fallback disables those flags and the managed capture handler together, and
masks writes from Fixes' map-load, unload and settings paths for that MP session.

The paired scenarios under `Testmods/PathfindingAcceptance/scenarios/MP-gate-capture-*.json`
use opposing human players. They compare owner, capturer and gate state on both
peers for an empty roof, a living defender and a dead defender who still qualifies
for Vanilla's candidate search. The scenarios trigger an APIShared repair using
a test-owned record, check the captured gate for another 400 ticks, and check its
state and the admitted filter after a confirmed save is loaded in a new lobby.

For the capture-only fallback check, use copies with `GateCapture.Arm` arguments
`["240","2","fallback","fixes-fallback"]`. End the scenarios after the synchronized
capture check and omit the save/reload steps and save evidence setting. In the
isolated test layout, start Fixes 1.31.1 with `SmarterSiegeAssassins.Enabled=true`
on the host and `false` on the client. The fixture withholds capture readiness on
the client and checks that every host siege search flag stays clear. It expects
Vanilla to block capture while either defender is still a native candidate.

## Gatehouse living capture integration

Host setting EnableGatehouseLivingCaptureFix (default true), gated by EnableMod. Permanent X64InlineHook at B7540..B7552; native/layout/byte/backend contracts and tests in tests/GatehouseLivingCapture.Tests/UpdateToNewDLL.md. Test-GatehouseLivingCapturePreflight.ps1 -RunTests validates installed public APIs and runs the actual-backend suite. Setting changes are atomic data writes; no published teardown. Keep Fixes soft dependency and test gatehouse capture alongside existing gate controls.

Validation completed 2026-10-07:
- 15,890 Assassin A*/Dijkstra, physical-transition and exact-publication assertions passed.
- 1,396 source-linked Assassin checks passed on the installed NativeX64 backend.
- Actual F4930 wrapper/publication methods compiled in an isolated memory fixture:
  exact entrance bytes/count, changed identity/policy/buffer and native exceptions passed.
- Shared source/API visibility, JSON, lifecycle, permanent-hook, XAML, CRLF, UnitAccess
  and Fixes compatibility preflights passed; existing native command/moat suites passed.
- APIShared public API regression now permits only the audited context parameter of
  TryStageWeightedRoute in addition to the existing native builder bridge exceptions.
- Elevated direct build.bat drivers completed for APIShared and BugfixesAndQoL.
  The first APIShared driver stopped in its public API test before runtime build;
  the corrected test passed before the successful driver retry.
- Installed standalone APIShared SHA-256:
  A1B08496BEE16EDCACB66B657BD342168F6B74B7F0508BF7F0ABC02F964A2DB1.
- Installed standalone BugfixesAndQoL SHA-256:
  1041E2AFFD6B90C2E3A33774B02E58F9F5EE64F7F4B1162CB2AB7C0FFF1799DE.
  Both match their local package DLLs. Build logs: _inspect/AssassinGateClimb/
  exact-route-APIShared-build-retry.log and exact-route-BugfixesAndQoL-build.log.
- No in-game acceptance claimed. Test roof orders on both gate sizes, owned/captured
  open gates and different approach sides, with Improved Pathfinding on/off.
## 2026-10-08: living-unit action guards

Native SHA-256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. The complete death/combat/removal chain is documented in the current baseline knowledge/GATEHOUSE_LIVING_CAPTURE.md; transient recruitment states and persistent slot identity in RECRUIT_TRANSFORMATION.md. Managed action guards use APIShared.UnitAccess.IsReallyAlive; snapshot property names and identity checks are preserved.

Existing synchronized movement generators and the poleturner/tanner idle-delay generator additionally test the low WORD at manager-relative unit offset 0x8F8 (record origin 0x65C, GameUnit+0x29C). This follows the existing IsAlive check at manager+0x6E4. No full-DWORD marker test, health substitute or new hook is introduced. Death-marked units follow the existing restore-and-replay path without changing tracking tables, speed or animation. The native upper marker word is deliberately ignored. Existing hook RVAs, patterns, pristine replay instructions, displacement checks, ownership and native-hash fail-closed policy are unchanged; no relocation fallback for this fixed layout is added. Revalidate the origin formula, installed GameUnit.N0000019A layout and full death/combat flow on native/interop updates. Workshop tests execute the actual emitted stubs with dying-worker and upper-word cases; movement parity tests cover exclusion without erasing recruitment tracking.

## Improved building preview (local QoL)

#### Native contract

Feature: local presentation only. Reference native SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Script Extender source commit 5908e1f12437deb7ef5f5b1dc2d64e301178fba3, tree c238441ea12db35ee36c5c5668d3c8fce0897295; installed enums and farm scales checked independently.

### Audited data flow

Input 0x90CD0 recentres the cursor by scale/2, passes the native manager, player, top-left XY, signed short mapper, scale and preview-mode byte to 0x77E60. Game and delayed construction 0x6D580 perform the same validator before any creation. This mod changes neither path.
0x619C0 generates square XY offsets 0..scale-1; 0x69850 reads them, changes footprint count and rotation-dependent sprite indices. Wheat/hops use 9x9; apple/cattle use 10x10. The validator reads logic at manager+0x898400 and terrain at +0x9D2500; River excludes a tile from coverage, otherwise OasisGrass, ThickFoliage and Foliage each add one separately. Coverage must reach scale squared. The independent green counter counts OasisGrass and ThickFoliage once each, never Foliage, and requires >=50; River excludes both counters (0x787C7..0x78878, final comparisons at 0x79898). Combined flags may compensate a zero-contribution tile; do not assume a simple percentage.
Native validity uses image+0x3A11EA4[y*800+x]; packed indices use image+0x402FF2C[y*3]+x. Coordinates are not packed indices. Layer capacity is 320800, including packed index zero. Manager image RVA 0x405EDB0.

0x5DD70 builds preview graphics. Input ABI void(manager pointer, int x, int y, signed short mapper, int scale). Capture manager+0x204E6FC before Vanilla (0 valid, 1 blocked, 2 out-of-map); +0x204E7EC is the one-shot alternate preview override, cleared by Vanilla. Alternate/queued preview calls from 0x63FB0 must not acquire markings. In the blocked path 0x7B060 tests collision, height, ownership and object blockers but not farm ground coverage. For farm types, it writes palette token 55 (red) or 62 (dark) to manager+0x3B3200. Valid placement instead builds the farm sprite/plot preview. Only replace existing 62 after Original, and only if the corresponding full-footprint requirement is deficient. Failed green coverage marks zero-green contributors; union the failed farm requirements.
Renderer 0x41D60 reads image+0x4411FB0 (manager+0x3B3200); 0x1A2D90 transports the colour at short record index 7 of 21. Director.Update consumes the exact frame buffer; GameMap.processTestMap copies floatColour and gameTile applies TilemapManager.tileColRed (#F94D01) for Vanilla token 55. The mod uses the existing token 60, TilemapManager.tileColBrown (#A84522), for ground warnings and only replaces token 62. Vanilla red takes precedence where an obstacle and a ground deficit coincide. Renderer clears consumed construction entries. Terrain, geometry, creation, costs and chores remain Vanilla.
These contracts are confirmed statically against the installed native image, disassembly and Managed/Extender sources. The user confirmed the first-stage red dirt/sand markings in-game. The user subsequently confirmed expanded counters and the shared tooltip layout in-game. The integrated local setting still needs a game test.

### Permanent detour

Entry RVA 0x5DD70; function range [0x5DD70,0x60CAC). Entry bytes: 48 89 5C 24 20 / 55; continuation RVA 0x5DD76 (push rsi).
Installed RedBird NativeX64 1.5.0.0: Indirect needs six bytes, displaced instructions are exactly the five-byte rbx shadow-space store and one-byte rbp push. They have no branches or RIP-relative operands; the trampoline must execute both and jump to entry+6. ABI-preserved registers/flags and stack follow Vanilla; no context callback, SIMD clobber, custom assembly or Rflags interpretation is used.
Allow only Indirect, refuse chaining, follow neither jumps nor calls. Confirm Scheme, DisplacedByteCount, target, copied trampoline bytes, continuation, FF25 patch, signed RIP pointer-slot displacement and pointed-to HookEntryPoint both before and after installation. Full body/direct-branch decoding plus baseline xrefs checks prohibit outside entries into (0x5DD70,0x5DD76).
Resolver first checks reference RVA/signature, then an executable-section unique pattern fallback. The fallback does not authorize changed manager/field layouts: this entire feature remains hash-bound and the resolved function must still match the audited RVA. Unknown hash, backend or conflicting hook disables only the feature with Error-level diagnostics; initialization candidates may roll back before publication.
Published hooks never disable, dispose or repatch. Logical active state is atomic; an inactive wrapper calls Original exactly once. Runtime, logger, callback and hook are static and outlive startup component destruction. A single Debug callback marker with milliseconds proves execution after startup cleanup; install/wait/first-mark Info reports were removed.

### Updating

Repeat the complete input/validator/footprint/preview/render/reset/construction audit; verify changed source and installed Extender/Fixes ownership; regenerate all references together. Native marker numbers are palette protocol tokens rather than terrain enums. Runtime uses named Extender domain enums. No semantic fallback exists for fixed native data offsets.

### Resource and tooltip extension, 2026-10-13

0x77E60 counts HasStone (bit 17), HasIron (bit 19), IsPitch (bit 31) before River exclusion. Quarry mapper 56 uses 6x6 and >=8; iron mapper 90 uses 4x4 and >=4; pitch mapper 91 uses 4x4 and >=1. No percentage or texture inference. The existing preview hook also captures suitable placements, without invoking another validator. Trees, rocks and Killingpit already receive Vanilla red; clearly visible buildings keep their deliberately omitted preview tokens. No additional missing object class was demonstrated.

Immutable snapshots carry mission SessionId, mapper and native top-left XY. Native workers never touch Noesis. APIShared BuildingRollover/GuiChecks Post observers are process-lived, use the Awake-confirmed Unity thread, and render only matching snapshots. MainControls map coordinates are converted through GameMapTile.gameMapX/Y and scale/2, matching 0x90CD0. Cancel, mission end/initialization and invalid/changed selections discard old snapshots. Pending camera rotation and GUI hover use minimum values. No time-based expiry, so pause remains supported.

The real Assembly-CSharp hash BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789 is checked before builds. Private HUD_Main HoverStruct/SelectedStruct/SelectedString/OtherVisible/OtherHighestPri are read only through validated reflection; HoverString is public. Public MainViewModel.Instance/HUDmain/RolloverBuilding_TooltipVis, MainControls.instance/CurrentAction/CurrentSubAction/overGUI/isOffWorld/getMouseMapTilePosition, GameMap.instance/pendingRotationtriggered/getMapTile and GameMapTile.gameMapX/gameMapY are compiled against the real assembly. Actual public signatures are additionally asserted by managed-contract checks.

Vanilla FatControler.setupText exposes 21 locale identifiers, matching BuildingCosts/BuildingLimit's 21 files; the plan's count of 22 was inaccurate. All 21 receive five labels. Arabic numeric fragments use Unicode LTR isolates inside the inherited RTL flow; both shared controls wrap within 440px. APIShared inserts its shared hosts immediately before the original cost rows in both variants, preserving BuildingCosts replacements and BuildingLimit contributions. Each patch Content has one root. Shared publisher usage and optional dependency ordering avoid competing HUD hooks; Fixes does not hook this preview entry.

### Shared tooltip layout, 2026-10-13

The user confirmed the expanded counters and markings work in-game, but rejected the prior split/moved tooltip layout. APIShared 0.9.0 now owns plain-text contribution hosts before both cost rows. Farm contributes Ground with maximum sort order, so ordinary contributions (including BuildingLimit) sit above it. Private HUD selection reflection moved to APIShared; the farm's native snapshot/cursor/session rules and permanent hook remain unchanged. BuildingCosts keeps cost/icon rendering but preserves the original left anchor. The old farm XAML patch and view model were replaced; installation removes that exact stale patch from local/installed packages.

### Local QoL migration, 2026-10-13

BugfixesAndQoL owns the preview detour and the Ground contribution. [PresetLocal] EnableImprovedBuildPreview defaults true, persists through the existing preset service and is gated by EnableClientFeatures. APIShared minimum is 0.9.0. Shared tooltip/public contracts are unchanged; optional consumers need no GUID-specific integration.

BuildPreviewStateStore atomically publishes immutable activation, generation, session and snapshot together. Activation/session changes increment the generation and clear actual counts. A captured producer can only compare/exchange against the same generation/session, so a late callback cannot republish into a newer activation. Unchanged snapshot values reuse the state and snapshot; soil and temporary preview buffers are still checked on every eligible native callback. The diagnostic eligible-tile traversal has been removed.

Native regression and full-image incoming-edge checks: tests/BuildPreview.Tests. Real Assembly-CSharp signatures, hash, installed NativeX64 Indirect scheme, six bytes, trampoline, pointer-slot and HookEntryPoint remain covered by Test-BuildPreviewPreflight.ps1 and the machine tests. Acceptance evidence and pending integrated-switch checks live in tests/BuildPreview.Tests/ACCEPTANCE.md. No allocation/FPS claim is made beyond the isolated production state publication path.

## Modsettings activation dispatches (1.0.196)

The current implementation replaces the former unconditional No Dogs / peace
patch installation with `PermanentNativeSwitch` and `NativeSwitchCatalog`.
Reference SHA-256 remains
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The complete feature audit is in baseline knowledge/MODSETTINGS_ACTIVATION.md;
its full-function incoming-edge, switch-table, data-flow and Fixes checks apply.
This paragraph supersedes the earlier description of the installation mechanism;
the original active No Dogs and peace semantics remain the reference.

No Dogs demand is `EnableMod && ShowMpAdvancedSettingsInSingleplayer`;
peace demand is `EnableMod && EnablePeaceTimeGameplayFixes`. Client is independent.
Each logical feature roots all prepared hooks before publication with demand=0.
All groups and following instructions are byte-validated before the first Enable.
A partial publication failure retains every rooted hook with demand=0; original
paths remain valid. Published code, pointer slots and pages survive process exit;
settings changes write only the one-byte native demand, never executable bytes.
There is no native/managed hot-path transition or setting-driven teardown.

The actual RedBird X64AssemblyPatch backend writes a six-byte RIP-indirect jump,
rounded to complete instructions; the existing two entry spans remain 16/18 bytes.
Near allocation and signed RIP reach, OverwrittenByteCount, target address,
complete original/copy bytes and the first following instruction are checked.
Info initialization logs contain start/end RVA, instruction lengths and following
bytes. Reaudit all spans and incoming destinations on a DLL/backend update;
a changed hash is rejected without a pattern fallback.

| Group RVA | Physical bytes | Copied active bytes | First following instruction bytes |
| --- | ---: | ---: | --- |
| `0x105520` | 7 | 7 | `833D46A46E0300` |
| `0x119050` | 16 | 16 | `33DB` |
| `0x124BB4` | 6 | 6 | `48895C2460` |
| `0x1256C3` | 6 | 6 | `48895C2460` |
| `0x1259F3` | 6 | 6 | `8B0529055403` |
| `0x156EAB` | 6 | 6 | `664239BC2B2C0A0000` |
| `0x17F3E0` | 6 | 6 | `460FBF8C291E070000` |
| `0x1867A0` | 18 | 18 | `4C03D9` |
| `0x1868B2` | 6 | 6 | `6683E92D` |
| `0x186976` | 6 | 6 | `B801000000` |
| `0x18699A` | 6 | 6 | `83F863` |
| `0x8A141` | 7 | 9 | `744E` |
| `0x8D360` | 6 | 8 | `740F` |
| `0x8D7BD` | 7 | 9 | `7409` |
| `0x8E05E` | 7 | 7 | `448B44244C` |
| `0x8E0D7` | 7 | 9 | `7409` |
| `0x8E5F8` | 7 | 9 | `7409` |
| `0x8EA59` | 7 | 7 | `4963C1` |
| `0x8EC9E` | 7 | 7 | `4963C1` |
| `0xABC88` | 6 | 8 | `741A` |
| `0xC70BA` | 9 | 9 | `0F858A010000` |
| `0xCA904` | 7 | 7 | `8B0D47B65903` |
| `0xCDD81` | 6 | 6 | `458B8850390000` |
| `0xCE2FD` | 7 | 9 | `7408` |
| `0xFFD94` | 6 | 6 | `833DC3FB6E0300` |

The dormant side relocates exactly the physical original instructions and jumps
to the first following original instruction. The active side relocates the full
audited group, applies the original 28 peace edits / No Dogs edit, and returns
after that group; starting-troop and wildlife prefixes retain their old guards.
The flag-neutral dispatcher saves RCX, reads demand with MOV/MOVZX/JRCXZ, restores
RCX and tail-jumps. It preserves incoming flags, stack, other GPRs and XMM state.

`Test-Modsettings.ps1 -RunNative` exercises the real installer in private executable
PE copies. It compares the full No Dogs function for 322,560 inputs across original,
old active, production off/on/off, validates every grouped/following byte, and
checks register/flag preservation, branch/RIP relocation and exact continuations.
Executable target bytes remain identical across settings changes. The existing
VanillaPeaceTimeNativeTests retains active start-troop/wildlife/peace coverage.
These offline tests do not replace live Mono, game UI or two-player acceptance.
## AI sell threshold safety (1.0.197)

BFQoL owns no executable bytes for this fix. Its default-enabled, synchronized Host
option `EnableAiSellThresholdFix` requests both safety flags from APIShared
`AiMarketSellPolicies`, registration `BugfixesAndQoL_Serp/ai-sell-threshold-safety`.
Effective activation is EnableMod && EnableAiSellThresholdFix on every peer.
The static registration survives startup cleanup and card/save changes; only its
logical activation changes. No Dispose/unpatch path and no per-sale managed callback.

APIShared 0.12.6 or newer is required. The SDK owns hash/backend/layout validation,
both 15-byte spans (0x3F1F3 and 0x29723), final stock recheck and cancellation via
0x2978B. Its UpdateToNewDLL.md section "AI market sell policies" is authoritative.
Reference native SHA-256 remains
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
No overlap with BFQoL's stone-reserve site 0x3F156..0x3F16A, Fixes' wheat-category
site or native price hooks. Disable the standalone AISellThresholdFixTest plugin
before the next game start; retain sources/evidence rather than deleting it.

## Update fallback, startup checks and remaining hash bindings (2026-10-22)

Procedure: [AGENTS/native-analysis.md](../AGENTS/native-analysis.md), section â€žPrÃ¼fkostenâ€œ.
- **Known native hash:** reference bytes only.
- **Unknown hash:** one section-limited pattern fallback whose result is cached in `BepInEx/cache/BugfixesAndQoL_Serp.native-cache.tsv`. The cache key is the native SHA-256 plus the mod version.
- The shared cache is `src/Core/Native/BfqolNativeCache.cs` over `Shared/Runtime/Native/NativeResolutionCache.cs`, saved once at the end of LibraryLoaded.
- The CrusaderDE.dll hash itself is cached across starts by path, size and write time (`Serp.file-hashes.tsv`).

**Notification skip age gate (`src/Notifications/NotificationQueueNativeContract.cs`)**

Skip uses the reference native SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
and a validated APIShared presentation ticket. An unknown image or missing
observation leaves the ordinary click and update paths available.

| RVA | Instruction or contract |
|---|---|
| `0x86680` | `DLL_RunTick` serializes native update with the engine call |
| `0xFE570` | Enter notification update and load the manager into `RBX` |
| `0xFE5C9` | `sub edi,[rbx+0xD8]`, `cmp edi,10000`, `ja 0xFE5DD`; displace 6, 6, and 2 bytes |
| `0xFE5D7` | Ordinary zero-selector branch when age does not exceed the bound |
| `0xFE5DD` | First media guard for native video and audio eligibility |

The incoming conditional jumps at `0xFE5A8` and `0xFE5BD` target the start
of the displaced span. The remaining path into the span is fallthrough
from `0xFE5BF`. The verified span has no interior incoming target. The
callback runs before the displaced instructions. For a pending click
that still identifies the live presentation, it sets the sampled time
in `EDI` to the 32-bit unsigned start time at manager `+0xD8` plus
10001, including wraparound. The original SUB/CMP/JA computes the age and
flags. Later instructions in the update do not read EDI before the
epilogue restores RDI. Keep input selection, application eligibility,
audio readiness, video idleness, stop-record output, and promotion in
their original owners. The UI does not write native message fields.
The skip patch has no native pattern fallback because the identity and
render transport have a hash-bound contract.

At startup check reference and live bytes and actual displaced length
before enabling. Recheck the published patch at mission starts via the
standard native guard. Verify the exact installed RedBird context
backend relocates the taken and fallthrough branches and that ordinary
age checks, media guards, expired and duplicate ticket rejection, and
timer wraparound behave as expected. On an updated game version audit
the entry, all predecessor and successor edges, EDI/flags, manager start
time, APIShared presentation transport, and foreign patches before
publishing any replacement span.

**Reference-first uniqueness checks**

Formation selectors (`ValidateUniqueEntry`), AI defense patrol, AI resource-shortage sleep, AIV defender position, AI wall targeting, control-group disband, healer attack, Lord control group and the connectivity observer used to rescan the executable sections to prove uniqueness, although their result must equal the reference RVA.

They now confirm the reference bytes when the hash matches and scan only for another build, so the behavior on an unknown build is unchanged. The second uniqueness scan of the workshop idle delay was removed; that feature is gated by the reference hash.

**SavegameMissingMap (managed)**

The SHA-256 gate of `Assembly-CSharp.dll` was removed. The fix is gated by the IL contract of the loaded methods:
- member checks;
- the `RunHookPlan` preflight of every transform;
- a JIT-compiled copy of each transformed method.

An update that keeps these methods keeps the fix; any IL change fails closed with `FIX_DISABLED`.

**Peace time / native switches (`src/Core/Native/PermanentNativeSwitch.cs`)**

Instruction boundaries are proven on the unmodified load image. Live, a foreign hook may already start at the boundary after a span; for example, the Script Extender's wall-targeting context hook starts at `0x8EA60` right after the peace-time span `0x8EA59..0x8EA5F`. Only `jmp rel32` or `jmp [rip+disp32]` is accepted there; any other live change fails closed.

**Still hash-bound: ExtendedShiftCommandQueue, Formation and FormationSpeech**

These features depend on the shared command runtime `UnitCommandPathRuntime`. It requires the reference hash and binds about 40 fixed detour prefixes (`src/UnitCommands/Native/NativeDetourContracts.cs`) and about 100 native constants. Deriving their own data addresses cannot keep them working after an update until that runtime gets the same fallback.

The audited anchors, with a second evidence for the Chore staging globals, managers, strides and speech call targets, are recorded in [MOVE_STAGER_DATA_ANCHORS.md](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/MOVE_STAGER_DATA_ANCHORS.md). Formation's `TribeUnitCountOffset 0x5C` and `MovementTargetAvailability 0x3A11EA4` have no confirmed anchor yet.

## Moat terrain restoration (2026-10-25)

Owner: BugfixesAndQoL `MoatTerrain`, host `EnableMoatTerrainRestoration` (default true).
Reference SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The feature is layout-bound. No unknown DLL may use these field/table offsets solely
because a code pattern matches. Unknown hash/layout or any failed span disables only
this fix, retaining Vanilla. There is no compatibility fallback for the grid layout;
it has not been independently derived for an unknown binary.

| Stage | Function RVA | Hook `[start,end)` | Length |
|---|---|---|---|
| TaskCreated | `0x59210` | `0x59359..0x5936C` | 19 |
| Excavated | `0x639C0` | `0x63A4E..0x63A5E` | 16 |
| Filled | `0x69470` | `0x694D3..0x694E2` | 15 |
| DirectPrepare | `0x6FE90` | `0x705BF..0x705CD` | 14 |
| BrushFinished | `0x6FE90` | `0x70940..0x70952` | 18 |
| BridgeRemoved | `0x622D0` | `0x6240E..0x6241F` | 17 |
| BridgePurged | `0x6CA30` | `0x6CADD..0x6CAED` | 16 |
| AreaRemoved | `0xED2E0` | `0xEDA8C..0xEDA9B` | 15 |
| BuildingPrepare | `0x6D580` | `0x6D8DF..0x6D8F3` | 20 |
| Replaced | `0x5D740` | `0x5D76F..0x5D783` | 20 |
| Vegetation | `0x108320` | `0x1085D0..0x1085E2` | 18 |
| VegetationUpdate | `0x109930` | `0x109A05..0x109A16` | 17 |

Every site has exact reference bytes and a section-bounded unique-byte pattern
resolver before installation. A moved pattern result is refused under the current
hash-bound semantic contract. Whole immutable function-body hashes, complete
instruction decoding, canonical DLL SHA-256 and the retained incoming-reference
audit qualify these spans; all live spans must still match before publication.
The installed RedBird X64 inline backend must displace exactly the recorded length.
All original instructions execute once at the original RSP, including external
calls and conditional branches. Full GPRs used by our operations and original flags
are saved/restored; our native operations use no XMM instructions or managed calls.

APIShared's `TerrainCellEditBroker` owns the Paint span at `0x7082E`. MoatTerrain
clears the accepted tile's history through `beforeWrite`, before the logic flags
change. The observer follows the native history buffer's activation, including
repair suspension. The clear operation `0x7AE50` (editor eraser and brush preparation)
arrives the same way as the broker's `Clear` event at `0x7AFF0`, which every accepted cell
reaches directly after the soil-zero write at `0x7AFAF`; BugfixesAndQoL no longer hooks
`0x7AFAF` (2026-12-11).

Data anchors: module+`0x405EDB0` tile manager; manager+`0x898400` uint logic flags,
+`0x9D2500` byte soil, +`0xB0BCA0` ushort building IDs; physical capacity 320800.
The task allocator's frame argument at original RSP+`0x50` is the native creation
mode (zero planned, nonzero completed/filling record). Task and vegetation pointer
operands remain the original validated native records; tile indices are zero-based
packed indices, not one-based unit/building game IDs. Bridge identity uses the
Extender `eStructs.STRUCT_DRAWBRIDGE`; flags use `TilePropertyFlag`.

ExtraFeatures height spans end adjacent to, or outside, these sites, including
`[0x694BD,0x694D3)` and `[0xEDA77,0xEDA8C)`. Their hooks and the command runtime's
entry detours are not relocated or replaced. The immutable load snapshot is used
for semantic validation; only our actual live spans are required to be pristine.
NativeSiteRegistry claims the complete group before the hook transaction.
Published hooks, memory and registrations remain rooted until process exit;
settings/load/end only change data and the native activation gate.

Release review 2026-10-27: prepare with `InstallOnCommit=false`, validate all prepared
handles, retain resources as soon as the save registration succeeds, then enable
the hooks and validate every installed span before publishing readiness. A throwing
first/partial Enable or post-write verification failure never reaches rollback or
buffer release. Failed publication remains logically inactive across settings and
mission changes. Only a candidate with neither registrations nor attempted patch
activation can dispose its transaction and free its buffer. The existing production
publication fixture covers these failure boundaries separately from native-byte tests.

Native-only per-tile work uses a fixed 641664-byte state allocation (64-byte header
and 320800 ushorts), bounded tile access and no searches, allocations, logging or
managed callbacks. The buffer is not a Vanilla field. The versioned binary record
is a 16-byte header plus 641600 payload bytes, below the 1 MiB public entry limit.
Schema/identifier and known entry `terrain` are persistence contracts. Save scope is
`SaveGamesAndMaps`, and `SimulationRelevant=true` uses APIShared's existing peer
agreement. Known empty/disabled state writes an explicit empty record; future opaque
records retain APIShared preservation semantics and cannot enable restoration.

The reflected `EngineInterface.threadLock` must remain a non-null private static
object and the normal save/map-save wrapper must retain that gate around native
saving. Recheck both the real managed field and locking IL on an update. No direct
private-member access, own transport or per-tile locking is introduced.

Update checks: re-audit the full capture, completion, bridge conversion, all terminal
removal and explicit replacement branches; verify each input register/stack source,
field layout, branch ingress, continuation, shared neighbor and live span. Run
`Test-MoatTerrain.ps1 -RunTests`, production Modsettings tests and relevant preset
checks. Fixtures substitute external native refresh/call boundaries and do not prove
actual game visuals, farm eligibility or real host/client acceptance. See
`_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/MOAT_TERRAIN_RESTORATION.md`.


## Tree-Blight decay (EnableTreeBlightDecayFix)

Hash-bound to FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Common event function 0x107A00 and growth 0x108320; exact half-open inline spans
[0x107A6C,0x107A7A) and [0x10838E,0x10839C), both 14 bytes. Reference patterns:
`41 FF C1 49 81 C0 9C 00 00 00 45 3B 4A 10` and
`66 83 BB 9A 00 00 00 00 0F 85 A9 02 00 00`. Following instructions are
`7C 9A` (jl 0x107A16) and `0F B7 83 98 00 00 00` (movzx eax,[rbx+0x98]).
NativePatternResolver validates the original load snapshot; moved matches are
refused until the complete semantics are audited. Live claimed spans must remain
original before installation. RedBird must displace exactly 14 bytes (3/7/4 and
8/6); there are no interior branch/jump-table/external entries. Re-audit these
properties on updates; a matching short pattern alone is insufficient.

Table RVA 0x31E220 is cumulative Int32 thresholds with seven entries per type.
Native woodland IDs 1..4 correspond to SE Chestnut/Oak/Pine/Birch and stage5 is 5.
Native record stride 0x9C, alive/type at +0x68/+0x6A, health/max +0x96/+0x98,
felled +0x9A, stage/progress +0xA4/+0xA8. SE struct offsets have a 0x18 header
translation. Event R8 points to type; R9D index and R10 manager feed the unchanged
loop tail. Growth RBX is record, RDI manager. Conditional bypass targets 0x1083B0;
original rejection is 0x108645. Global raw mode 0x3665F28, frontend 0x3665ED8,
scenario state 0x3665F90 and bucket selection must retain their audited semantics.
Mode 1/6 are editors, not played Freebuild. Preserve all original growth gates.

Validate both sites together, registry group TreeBlightDecay (exclusive), then
commit one owned permanent transaction from LibraryLoaded. Keep published hooks
and the 32-byte native state rooted for process lifetime. Changes only write the
aligned enabled flag; verification failure after publication cannot reactivate it.
No load scan, extra RNG, managed per-tree callback, save/network extension or
health/resource/worker reset. Preserve Extender entry 0x108320 and observer
0x108518, and recheck Fixes/APIShared spans on update.

Run tests/TreeBlightDecay.Tests (the production emitter, x64 native fixtures),
production Test-Modsettings.ps1 and relevant HostClientPresetTests. Keep in-game
Vanilla/RandomEvents, Freebuild/skirmish/mission, Save/Load, real host/client,
occupancy cleanup and paired 800x800 load/event/throughput acceptance separate from
private-memory fixture results. Full audit and ABI details:
`_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/TREE_BLIGHT_DECAY.md`.

## 2026-10-26: editor terrain region publication

The editor-only correction consumes SE Post events for type painting/clearing, all
height tools, deletion and vegetation, armed only after APIShared editor completion.
It records pending changes, deferring both invalidation and forced rebuilding until
the primary mouse button is released. Work runs at the permanent managed preparation
postfix inside the real EngineInterface.threadLock, before DLL_RunTick/cursor work.
No map-start flood, per-tile managed hook or competing native detour is installed.

Reference native SHA256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Call-only target: region rebuild RVA 0xE49D0, Win64 int(context*, int force). The
production binding now belongs to APIShared `PathComponentRefresh`. Its audited
load image checks force -> dirty+6C, countdown gating, generation +74 and dirty clearing.
The shared binding requires the reference hash and validates the SE context address.
Context and generation/dirty access use the public installed SE view, whose two
field offsets are independently fixed by those decoded native instructions.
No stock component-buffer pointer/capacity is cached; foreign relocated buffers and
the existing command-runtime E49D0 entry detour remain authoritative.

The pre-cursor boundary validates actual public managed signatures, unique
preparation/native calls and engine Monitor/finally order; it also requires current
ownership of that lock before native work. Missing/ambiguous patterns, unavailable
APIs, unknown managed boundary or unsuccessful native publication disable only this
feature with a millisecond-timestamped error. Pending edits are consumed before the
call so nested changes survive. A generation changed AFTER the latest completed
edit AND clean dirty flag avoids a redundant rebuild; a mid-stroke rebuild cannot
cover subsequent unmarked edits. All patches/subscriptions
remain rooted until process exit; the master switch changes logical activation.

Release batching (2026-10-26): a permanent prefix on the real private instance
EditorDirector.Update() samples physical Mouse0 only for a pending batch. The IL
contract requires primary-button down/held/up ownership. SE KeyManager events are
not authoritative here: their independent state machine is UI-filtered and can
arrive before or after the editor's native-facing release. Unity input is never
queried on the engine thread. A batch-tagged atomic snapshot starts unknown, so
stale samples from a retired batch/session cannot release a later batch. Focus
loss publishes release; focus gain requires a fresh sample. While held/unknown,
the engine callback returns before reading path context, generation or dirty.
Only a released pending batch can request invalidation, once immediately before
its forced live rebuild. Actual delayed edits remain pending for another pass;
there is no timer or suppression of independent Vanilla rebuilds.

Audit: current baseline knowledge/EDITOR_REGION_REFRESH.md. Tests: production
RefreshState, installed member/IL preflight, and unchanged canonical flood/query
execution in private PE memory. Fixture memset and input graph are explicit
boundaries; real GUI and continuous-drawing latency need game acceptance.


## Endansicht nach der Zuschauer-Auslagerung (2026-10-27)

Die verwalteten Einstiegspunkte `HUD_MissionOver.ButtonClicked(string)`,
`GameData.Scenarios.setGameOverState(int,int,int)` und
`OnScreenText.addOSTEntry(eOnScreenText,int,int,int,int,int)` besitzen genau einen
APIShared-Hook je Stelle. Keine direkten Hooks der beiden Verbraucher mehr.
Bei einem Spielupdate Signaturen und Reihenfolge erneut prüfen: Spielende-OST
bereitet den Lobbyersatz vor dem Abbau der Teilnehmer vor; positive Endzustände
verwerfen eine Statistikvorschau vor dem Vanilla-Aufbau. Vorschau-Exit unterdrückt
Vanilla und Lobby-Deferral unabhängig von der Registrierungsreihenfolge.
Verzögerte Originalfortsetzungen sind an Aufrufthread, Sitzung und Ansicht gebunden.

Spectator besitzt Perspektive, Berichte/Verbündete, Save-Herkunft, Statistikvorschau
und den synchronisierten Zuschauerwechsel nach Ausscheiden. BugfixesAndQoL behält
Aufgeben, Lobby-Rückkehr und allgemeine Statistikabzeichen. Die native Niederlage
bleibt beim vorhandenen PlayerDefeat-Dienst; keine neue native Eingriffsstelle.

## Shared presentation ownership, 2026-10-27

APIShared 0.18.0 now owns the `0x41D60` visible-map entry. This mod registers its
render observer and toggles demand; it no longer installs a competing frame hook.
The original parameters and execution remain unchanged. Native contract and ABI
coverage are maintained in APIShared/UpdateToNewDLL.md and VisibleMapRenderTests.
Pause-menu extras use IngameMenuActions; Vanilla Quit keeps its original command.
Spectator statistics use the existing menu Close path (pause restoration), refresh
inside MissionOver, and the MissionOverEvents preview-exit contract. The Spectator
placement freeze exemption is scoped to active placement; report access independently
requires its enabled spectator perspective. BFQ retains no spectator report hook.

## Human Lord return teleport policy (shared service migration, 2026-11-27)

Reference image remains SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
APIShared0.79 owns the common unit-relocation entry and its sixteen displaced bytes at19BA40, resume19BA50. BQoL registers an exact-Lord policy through `APIShared.Units.UnitRelocationService`; it no longer claims `Lord.HomeTeleportGuard`, installs an entry hook, inspects a private stub prefix or calls a trampoline directly. The shared service retains the original native caller category before any managed wrapper, and bypasses managed policies for uninterested unit types.

The BQoL rule is unchanged: veto a live human-controlled Lord whose requested X and Y both equal its stored home, except the explicitly preserved Vanilla invalid-standing-terrain recovery. The shared service maps the audited original183014 return to `InvalidStandingTerrainRecovery`; raw caller addresses remain private. The failed-home-route call15ABD1 is an ordinary native origin and remains subject to the rule. Explicit API requests also respect active policies.

BQoL validates its own public GameUnit layout (life/type/owner/GID/homeX336/homeY338) and the AI lineup binding before registration. `LordTeleportPolicy.ValidateAiLineUpAnchor` verifies the independent28A7D RIP-relative anchor and the Extender's resolved native lineup; public `IsAIPlayer` reads that same native player table. Human/AI classification does not depend on UI selection or the local player. The pure production predicate and typed-identity tests remain under `tests/LordTeleportGuard.Tests`; generic prologue, register/flags/XMM/stack, original provenance and hook-health machine tests belong to APIShared.

`EnableMod && EnableLordReturnTeleportFix` updates the process-lived registration handle. No executable bytes are restored for settings changes, mission end or Unity startup cleanup. The API service is installed on explicit startup demand and owns the lifetime/integrity of its hook. Loss remains unavailable; new errors and actual availability are separate contracts. A normal SDK update with no relocation-service demand installs no competing hook against an older BQoL owner. Unsupported legacy owner/new-service combinations are refused rather than adopted through private machine-code assumptions.

The complete original native Lord/caller audit is retained in the current baseline `LORD_HOME_TELEPORT.md`; the earlier private-owner implementation is available in Git history. This ownership migration does not expand existing gameplay/editor/multiplayer qualification by itself.

## Peace-time civilian building proximity (2026-11-02)

This consumer adds no native site. It registers a civilian-only Limit of3 through
APIShared.Buildings.EnemyProximityPolicies and reads actual active peace through
APIShared.Simulation.PeaceTimeState. APIShared/UpdateToNewDLL.md owns those native
contracts. Existing VanillaPeaceTimeNativeContract patches remain independent.
Recheck standalone operation, legacy-ExtraFeatures refusal, native expiry/save
state, soldier/building exclusions and priority of ExtraFeatures rebuild vetoes
when either SDK or native library changes.

## Delayed prebuilt AI storage sections (2026-11-04)

Reference native SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
`PrebuiltAiStorageFixRuntime` adds no native hook. Its prebuilt-player bitfield
reference is the `MOV ECX,[RIP+disp32]` at RVA `0x95FF8`, validated against the
same instruction pattern as the existing prebuilt-workshop correction. The
target is derived from displacement bytes `+2..+5` and instruction end `+6`;
the following player-bit setting and `0x55F50(...,100)` call establish the role.
Only the audited native hash is admitted. There is no unknown-build layout
fallback: a matching code reference cannot establish the fixed building and
AIV structure contracts. Resolution/layout failure leaves this feature inactive.

The storage adjacency branch at `0x7897F` (stores), `0x789FF` (granary), and
`0x78A7F` (armoury) calls `0xC72C0`, which requires an initialized same-owner,
same-type neighbor. `0xB47E0` creates `NeedsInit` records and immediately registers
the first yard through `0xD0630`; only the later `0xC60F0` dispatcher changes
state 1 to 2. The shared startup queue waits for that regular initialization.
Creation uses the Extender's `CreatePrefab` with active Vanilla placement rules.

For unconfirmed spawns, the support warning samples the synchronous Extender
placement validator Pre/Post events during that exact placement attempt. On the
same fixed hash, the Extender tile-manager address must match module RVA
`0x405EDB0`. The validator at `0x77E60` writes the Int32 rejection state at
tile-manager +`0x204E6FC` and can write a reason at +`0x204E704`. The caller
at `0x6D608` treats every nonzero state as blocked, including state 2 written
at `0x798D1`. The reason may survive a later validation, so the warning reports
its before/after values and marks equal values as possibly stale. If the address
or the event pair cannot be validated, the warning reports `validation=not-observed`.
These observations do not write either field or change the placement outcome.

The success bookkeeping mirrors `0x51790`: RVA `0x5214D` writes ushort 1 at
building-manager + id*`0x32C` + `0x324` (GameBuilding + `0x2C8`, named
`p_UnknownRelevant17`); `0x52174` writes step state 3 and `0x5219F..0x521B1`
writes rebuild delay 10 on success. The manager prefix is `0x5C`. A yard consists
of four records; mark the final record captured from that synchronous constructor,
not an assumed adjacent ID. `0x31000` only adjusts workshop goods and has no
storage effect. Existing confirmed sections retain their building flags while
matching prepared AIV retry frames become Built/10.

Recheck public SE AivVillageState stride `0x6D98`, MaximumBuildStep +`0x20`,
BuildStep stride `0x0C` with state/delay/type/payload at `0/1/2/8`, the real
selected-village mapping, all four yard records, first-yard Fixes policy, and
new-game/save/replay/multiplayer behavior when updating Native or Extender.
Source and offline tests do not establish actual game or peer acceptance.

### Pitch/stairs variant B integration

Reference DLL SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Purpose, log markers, test procedure and dated runs: [docs/PITCHSTAIRS.md](docs/PITCHSTAIRS.md). Vanilla audit: [PITCH_STAIRS_HEIGHT.md](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/PITCH_STAIRS_HEIGHT.md).

Owner: `src/PitchStairs/NativeCode.cs`, `PitchStairsRuntime.cs` and `PitchStairsActivation.cs`. Scope: native corrections only; NetworkMode 1; versions and minimums per [info.json](info.json). Host option `EnablePitchStairsFix` is `[SyncHostOnly]`, default/reset true, under HostSiege / Fixes.
Installation success requires matching native contracts. No normal multiplayer desync has been demonstrated.

Owning feature: variant B of the pitch/stairs fix. Pitch keeps the ground height in HeightGrid.
The audited pitch creation, overbuild, load, render and placement compensation paths are adjusted.
General fire spread and pitch-chain comparisons preserve Vanilla's virtual height, including
the terminal restoration window; ordinary damage and disease use actual ground height.

### Contract and failure behavior

- **Atomic set:** all fourteen sites are one feature unit. One `HookTransaction` (`RollbackAndThrow`, `OwnsHooks`) and one exclusive `NativeSiteRegistry` claim (`PitchStairsVariantB`) cover them. A partial installation never becomes active.
- **Validated before commit:**
  - installed hash equals the reference hash;
  - `NativePatternResolver` finds each site at its reference RVA;
  - image and live bytes match the site bytes;
  - the following bytes are unchanged;
  - instruction lengths match;
  - the `X64InlineHook` probe reports `DisplacedByteCount` equal to the span;
  - every stub assembles and decodes.
- **Validated after commit:** each site holds `FF 25 00000000 <stub>` followed by NOP padding.
- **Activation:** installation validates the complete set and early Extender manager crosscheck but leaves the native enabled word zero. The first `BeforeLoad` snapshots `ready && EnableMod && EnablePitchStairsFix` after save/MP settings restoration. Four permanent managed loader wrappers (`loadMap`, `LoadSaveFile`, `LoadMapFile`, `newMapEditor`) publish it inside one continuous validated `EngineInterface.threadLock` scope through the original load. This closes the queued-old-tick gap and supports either APIShared/BFQoL hook order. Duplicate/nested notifications cannot resnapshot. End discards an unpublished snapshot; a published rule stays unchanged after mission end, failed/replaced loads, settings callbacks or diagnostics. Only another session's actual load can apply its new snapshot. Installation failure leaves Vanilla selected. No mid-world disable or executable repatching is permitted.
- **No fallback for another DLL:** there is deliberately no pattern fallback. The tile-manager offsets, the table offset and the stub spans are proven only for this hash. Another hash leaves the mod inactive and logs `PITCH_STAIRS_UNAVAILABLE`.
- **Lifetime:** hooks are never restored after publication. The plugin component is destroyed by the startup cleanup; the runtime stays rooted through static fields.
- **Second evidence for the data layout**, decoded at install time:
  - tile manager `0x405EDB0` from the `lea rcx` at `0x71956` in `0x71670`;
  - Structure `+0xB0BCA0` from `0x62F04`;
  - DefaultHeight `+0xDCCAC0` from `0x62F0F`;
  - MiscDisplay-to-Structure delta `-0x3FA2A0` from `0x804FA`;
  - Height `+0xD7E5A0`, Logic `+0x898400`, MiscDisplay `0x4F64CF0` (image RVA), the table offsets `0x7080`/`0x7090` and the call target `0x6B910` from the displaced blocks themselves.
- **Early cross-check:** before claims, allocation or hook publication, the Extender's `GameGlobalsManager.GameTileManagerVA` must equal image + `0x405EDB0`. A mismatch refuses initialization. Mission start never changes an already published map's height rule.
- **No instruction inside any span is a branch target** (full `.text` scan). Boundary targets are allowed: `0x6CCFC`, `0x80541` and `0x68EC0` are continuations.

### Sites

| Site | RVA / span / continuation | Original block | Enabled behavior | Flags after the skipped instruction |
|---|---|---|---|---|
| pitch-lowering (in `0x59380`) | `0x594C1` / 18 / `0x594D3` | `lea eax,[rdx-4]`; `movzx ecx,al`; `cmovbe ecx,r9d`; `mov [r8+rsi+Height],cl` | Store skipped; height stays as it was. The first three instructions run before the guard, so `cmovbe` consumes Vanilla's `cmp dl,4`. | `mov` sets no flags |
| aiv-pitch-restore (in `0x6CB20`) | `0x6CCED` / 15 / `0x6CCFC` | `add byte [rdx+rdi+Height],4`; `mov eax,[rdi+rdx*4+Logic]` | `add` skipped. The height was rebuilt just before from DefaultHeight plus the mapper offset. | next consumer is `bt eax,0xC` |
| manual-pitch-restore (in `0x6F230`) | `0x6F6AD` / 18 / `0x6F6BF` | `test al,8`; `je 0x6F6C1`; `and eax,~8`; `mov [rbx],eax`; `add byte [r12+r13+Height],4` | `add` skipped for stairs and walls; the ground under pitch is never lowered. `je` is re-encoded with its absolute target. | next consumer is `bt eax,0xC` |
| load-pitch-normalization (in `0x804C0`, called by `0x7D510` in `0x71670`) | `0x80530` / 17 / `0x80541` | `movzx eax,[r9+Default-Height]`; `cmp al,4`; `jb 0x80541`; `sub al,4`; `mov [r9],al` | Default ≥ 4: Height = Default (Vanilla: Default−4). Default 1..3: a pitch tile at height 0 without wall or structure is raised to Default; otherwise unchanged. The loop return value (eax) is unused by `0x7D510`. | next consumer is `add rdx,2` |
| render-pitch-height (in renderer `0x41D60`) | `0x43357` / 17 / `0x43368` | `movzx eax,[rbx+r9+Height]`; `mov eax,[r9+rax*4+0x7090]` | Reads the ordinary table entry `+0x7080` instead of the +4 compensation `+0x7090`. | identical (`mov`) |
| placement-pitch-height (in the simulation tile pass `0x65830`, block from `0x676F0`) | `0x68EAD` / 19 / `0x68EC0` | `mov eax,0x2000`; `test word [rbp+r13*2+0x4F64CF0],ax`; `jne 0x68EC0`; `add esi,4` | `add esi,4` (pitch compensation before `cmp esi,0x88`) skipped. | next consumer is `shr edi,3` |
| fire-source-height (in `0x99420`) | `0x997B4` / 19 / `0x997C7` | `movzx edi,[rcx+r15+Height]`; `cmp ax,4`; `jge 0x99952` | A valid, non-restored PitchTrap source uses max(0,h−4); a terminal restored source keeps h. | entry flags dead; `cmp ax,4` recomputes them |
| fire-neighbor-west / -east / -row-a / -row-b (in `0x99420`) | `0x997DB`, `0x99824` / 15 / +15 | `lea edx,[rcx∓1]`; `mov rcx,r15`; `call 0x6B910`; `sub edi,eax`; `mov eax,edi` | A valid, non-restored PitchTrap neighbor without structure uses max(0,h−4). A restored neighbor keeps the original query result. | `sub edi,eax` recomputes them |
| (same, row variants) | `0x9987C`, `0x998D1` / 15 / +15 | `add edx,[rbx+rcx*4+0x402FF38/20]`; `mov rcx,r15`; `call 0x6B910` | as above | same |

Fire-neighbor stub contract:

- The adjust decision runs before the call; the stub then takes one of two call paths. Neither touches the stack, so the callee runs with Vanilla's `rsp` and home area.
- The plain path (disabled, out of bounds, restored marker, no pitch flag, or a structure on the neighbor) is Vanilla's block, including the flags the callee leaves behind. The row variants end with the call itself.
- `rax`, `rcx` and the entry flags are dead at these calls (not arguments; clobbered by the callee).
- `0x6B910` itself is not patched: it has more than 40 callers. The current BFQoL source contains a contract entry but no installed detour; the original call target is preserved.

DEVDIAG builds only: both fire stubs also count their executions (`fireSourceCalls`, `fireNeighborCalls`), and the source stub counts pitch tiles and those with the visibility bit `0x2000` (`fireSourcePitch`, `fireSourcePitchVisible`). The bit is only observed and never changes the decision. The increments sit where the flags are dead. Release stubs contain none of them; StubTests checks both variants.

### Fire spread: why it is adjusted, and the limits of the adjustment

The user decided to keep Vanilla's fire behavior. Vanilla initially stores pitch 4 lower and its spread code reads that raw height. Both stubs therefore subtract 4 for non-restored PitchTrap tiles; the terminal restore window keeps Vanilla's restored height. Overbuild clears the flag: AIV at `0x6CCE3`, manual at `0x6F6B1`.

**Do not test MiscDisplay `0x2000` here.** Measured and audited on 02.11.2026 ([docs/PITCHSTAIRS.md](docs/PITCHSTAIRS.md#dated-evidence-02112026-eleven-site-builds), baseline section "MiscDisplay 0x2000 on pitch"):

- On pitch, `0x2000` means "visible to the local player". The simulation tile pass `0x65830` clears it at `0x682D9` and sets it again at `0x683D8` for burning pitch and for pitch of the local player's team.
- The bit therefore differs per client. Vanilla uses it only to draw visible pitch as a ditch: the renderer at `0x43347` and the cap at `0x68EB2` skip the +4 compensation for it.
- Excluding it would leave all own, allied and burning pitch unadjusted, and in multiplayer it would make fire spread depend on the local player.

The terminal restore window is tracked by a native byte map. A restored pitch source or neighbor
keeps its raw height; only a non-restored pitch field uses max(0,h-4). The pitch-to-pitch comparison
also saturates both local operands, so low defaults do not change its ignition decision.

### Terminal markers and the three additional sites

State bytes 0..95 keep their existing meanings; byte[320800] starts at +96, total 320896 bytes.
Marker 1 means the exact native burn-out writer restored the field. Each new pitch creation clears
its marker. Removal needs no hook because a marker without PitchTrap has no effect.

| Site | RVA / span / continuation | Original block and register contract | Enabled behavior |
|---|---|---|---|
| load-marker-bootstrap | `0x804C0` / 18 / `0x804D2` | `mov [rsp+8],rbx`; `lea r9,HeightGrid`; `mov r11d,320800`, lengths 5/7/6. Store at original RSP; emit the decoded LEA target as MOV R9,absolute. Save scratch GPRs and flags. | Clear 40100 qwords; scan occupied native records once to reconstruct low terminal markers. No managed call, SIMD or direction-flag change. |
| burn-out-height-restore | `0x7D497` / 17 / `0x7D4A8` | Load DefaultHeight into EAX and store AL in HeightGrid, lengths 9/8. The following state=-1 write remains Vanilla. | Replay originals; mark the valid ECX tile as restored, preserving registers/flags. |
| pitch-chain-height | `0x7D411` / 14 / `0x7D41F` | `movzx ecx,Height[neighbor]`; `mov eax,r12d`; `sub eax,ecx`, lengths 9/3/2. Continuation is CDQ. | Saturate EAX and ECX by subtracting 4, then original SUB. R12 stays unchanged; ECX is dead after SUB and SUB supplies the comparison flags. |

Bootstrap records: `manager +0x2038E44 + id*20`; PackedTileId int32 +0, occupied OwnerId
int16 +8, signed State +0x10. Iterate IDs 1..<min(signed PitchIdLimit,4000), with no scan for
limits <=1. PitchIdLimit is manager +0x204C6C4. Mark only state -1, valid tile and Default<4.
Default>=4 is relowered by Vanilla on every load, including state -1, so its marker remains zero.
Default<4 terminal height is retained by Vanilla, hence its marker must be reconstructed.
The ordinary tile normalization does not overwrite these markers. PackedTileId precedes the
Extender descriptor's GlobalId; its Reserved/IsAlive members are not used as native record contracts.

Every new map access uses an unsigned index bound. Out-of-grid neighbors take the untouched
native query path: native manager padding does not imply padding in the new marker allocation.
Known raw record layout remains hash-bound. Independent decoded anchors in 0x695C0/0x65830
validate the limit, record base, occupancy and terminal-state displacements before installation.

All three spans have no direct interior branch/call targets in the installed .text scan or current
baseline xrefs. At update time repeat that scan, foreign-owner checks and actual RedBird span probes.
The current source tests additionally execute complete original native load, pitch chain, terminal
restore, cleanup and replacement paths with the production generators in a private PE image.

DEVDIAG expectation: terminal pitch remains included in fireSourcePitch, but does not increment
fireSourceAdjusted. Equality of those counters is therefore not an invariant after this correction.

### Not adjusted (accepted or open)

- **Unit stand height and speed** (`0x19B260`, `0x184FD0`, `0x182B00`): the artificial height step disappears. Accepted by the user; still needs checking in game.
- **Fire effect height** (`0x7D44B`, `0x9C430` uses the raw height): needs a visual check.
- **Ranged targeting, projectile hits and disease:** intentionally use actual B ground height. Private native fixtures compare B pitch with ordinary ground at projectile hit-band, ranged correction +/-70 and strict disease height 120 boundaries. Ranged sight/target predicates and presentation sinks are isolated; live LOS, APIShared disease-rule interaction and gameplay remain acceptance checks.
- **Visible pitch is drawn at ground level** instead of as a ditch 4 lower; hidden enemy pitch looks as in Vanilla. This matches unit and fire-effect heights, which also use the raw height. The user checked this in game on 02.11.2026 and accepted it.
- **Editor:** loading a map into the editor goes through `DLL_LoadSaveGame` (`bLoadingEditorMap=1`) and therefore reaches `0x804C0`; this was observed on 02.11.2026. Only a new editor map (`0x85E90` → `0x5BC70`/`0x87D10`) bypasses it, and such a map has no pitch yet. No managed editor normalization is needed. Other paths outside `0x71670` are still reported by the DEVDIAG scan `PITCH_STAIRS_SCAN`.
- **Stairs already raised by +4 in old saves** carry no pitch flag any more and are not repaired.

### Re-audit on a new DLL

- Repeat the full `.text` height-writer and compensation scans of the baseline (sections "Complete pitch-drop writer and compensation inventory", "Pointer-walking grid loops" and "Further height consumers and the pitch-bit scan"): all −4 stores, +4 restores, `PitchTrap && !0x2000` compensations, `0x804C0`-like loops and functions that access Height and test bit 0x8.
- Then re-check every site's control flow, register and flag liveness, incoming edges, the 0x6B910 callers and foreign hooks: Extender detours, BFQoL/ExtraFeatures/APIShared sites and the Fixes clone.
- Then rerun the migrated `tests/PitchStairs.Tests` suite (`BugfixesAndQoL.PitchStairs.Tests.exe`), including the activation/lifecycle cases. Historical testmod executable identity: `PitchStairsTest.StubTests.exe`.

### Backend block guard

The generator compares the instructions RedBird displaces with the audited decode of each site: Code, length, displacement, immediate and branch target. A mismatch throws during `Commit` and rolls the transaction back. Both are decodes at the real site address; a backend that decoded elsewhere would therefore fail closed.


The complete original testmod documentation was migrated to [docs/PITCHSTAIRS.md](docs/PITCHSTAIRS.md); its dated eleven-site runs and fourteen-site offline result retain their original build/log identities. They do not certify the integrated fourteen-site implementation. There is no new MP start broker: that separately deferred work is preserved under `.work/a/pitch-fix/001/deferred-mp`.

## AI Outpost retarget after defeat

Owner: `AiOutpostRetargetFix`. `EnableAiOutpostRetargetFix` is a default-on synchronized host setting and is combined with the mod master switch. Native installation is gated by the actual shared DLL hash check against `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. See [the Vanilla audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/OUTPOST_ATTACK_RETARGET.md).

- Exclusive inline site `0x30675..0x3068B` follows the busy check and precedes the signed target load. Validate bytes, 8+5+9 instruction span and continuation. The only incoming branch to the block is `0x3065A` to its start. The reference resolver can scan for the exact block if the reference bytes differ, but publication still requires the audited RVA and all the hash-bound data and entry contracts. A hook match alone cannot establish the AI-manager and field layout on another hash.
- Win64 selector `0x2A720` takes AI manager `0x404C950`, owner and tribe ID, and writes the target in place. Lord validity helper `0x187E60` takes unit manager `0x67E8400` and player ID. Validate their live prologues and register them as observed spans to reject overlapping writers. Register the complete inline block before patching. A failed initialization leaves this feature inactive.
- Tribe manager `0x7CC6720 + 0x2A + tribeId*0x688` yields the Extender record. Target player is signed Int16 at `+0x620`, cached building is Int16 at `+0x622`, and cached global ID is UInt32 at `+0x626`. WinLoss is a UInt32 enum at `0x379D014+playerId*0x583C`. Native Lord lookup tables are `0x3A0F9F0+playerId*2` and `0x3A0FA04+playerId*4`. Unit slot checks use `0x67E8400+unitId*0x490` with alive word `+0x6E4`, identity dword `+0x6F0` and death word `+0x8F8`. Reconfirm all native anchors and the typed Extender offsets on updates.
- The stub checks demand, slot bounds and the current target directly in native code. Busy, disabled and living-target cases preserve Vanilla. A live Lord in NeedsInit is given the original update while it initializes. For an invalidated target the callback rechecks native Lord validity unless loss is official, then runs the original selector and validates its result before clearing the cached building pair. The displaced instructions read the resulting target once and resume Vanilla. RSP is aligned at the site. The stub restores the original flags, volatile GPRs and XMM0–5 around the slow callback, with the Win64 shadow space reserved.
- The transaction, delegate and demand byte are rooted by the process-level BugfixesAndQoL runtime. Settings updates change the demand byte only. The same native update runs on each peer, and no independent tick publisher, queue or save data is required. `AiOutpostRetarget.Tests` executes the production emitter with the installed RedBird backend and a native callback stand-in. Gameplay and two-peer acceptance separately require observing the order Vanilla issues after the target changes.

### Temporary Center of Power trace [DEVDIAG]

The observation span `0x30651..0x3065F` follows the call at `0x3064C` to the native busy check `0x2DC30`. On the audited Outpost DLL hash it contains RIP-relative LEA (7), TEST EAX (2), JE (2), and XOR R15D (3). Register R13 carries the AI manager, ESI the one-based tribe ID, and EAX the unmodified busy result. The relocated TEST determines the original branch to `0x30675` when ready. The busy path resumes at `0x3065F`. No native branch or xref enters the span interior. The diagnostic owns only this span. The production retarget hook remains at its independently validated site.

The trace opens on Center of Power and remembers the observed native wave members by slot and global ID. A Lord kill event or native Lord loss opens a 1,600-map-tick observation window for the wave. Successful retarget also starts the window when the loss marker was unavailable. The Extender command event is recorded as a request, since intervening subscribers can change its arguments. The per-member snapshots record actual command, state, path fields and position, and distinguish detached, dead, reused and unreadable members. The native exclusion word at GameUnit `+0x428` is sampled as raw state. `0x11DD10` writes it and `0x11B520` checks it. A snapshot of the word alone cannot prove which branch set it.

Look for `OUTPOST_TRACE_READY`, `START`, `WAVE`, `LORD_KILL` or `LOSS`, `GATE`, `RETARGET`, `ORDER_REQUEST`, `UNIT`, `SAMPLE`, and `DONE`. `ERROR`, `LIMIT` or `TICK_FALLBACK` qualify the evidence. Match the last Lord and melee attacker identities to the same wave, then compare member tiles and path state across samples. A second loss after the first window can still log the target change but does not reopen that wave's member trace. A prepared build or successful hook install is separate from gameplay evidence.

## Siege crew timeout reset

The [standalone test mod investigation](docs/SIEGE_CREW_INVESTIGATION.md) preserves the earlier observations and diagnostic runs.

The supported native image is `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. The patch acts only in the successful full-crew loops of the tent building handlers. A failed spawn or an incomplete crew follows the original branch without entering a stub.

| Tent | Function RVA | Displaced half-open span | Vanilla writes | Unit manager register |
| --- | --- | --- | --- | --- |
| Arab ballista | `0xA65A0` | `[0xA68EF, 0xA6900)` | `664689B42918090000 4288B42986090000` | `r13` |
| Catapult | `0xA8E40` | `[0xA916A, 0xA917B)` | `6646898C2918090000 4288B42986090000` | `r13` |
| Trebuchet | `0xA93C0` | `[0xA97F6, 0xA9808)` | `6646898C3118090000 42C684318609000000` | `r14` |

In each span, `rcx` is a one-based unit ID multiplied by the native `0x490` stride. Add that displacement to the manager register. Vanilla writes main state 5 at `+0x918` and the low visual byte at `+0x986`. The stub prepends a signed 32-bit timeout reset at `+0x974` on the same record. The dispatcher increments this field for bound engineers at `0x1832C7` and resets it for matching siege crew at `0x1839C0`. The engineer state handler releases the engineer when the counter is greater than 120 at `0x14C3E0`. In the debugger's GameUnit view the counter is at `+0x318`, which overlaps the first crew global ID field used by siege devices.

The spans contain exactly two complete MOV instructions. No direct branch or exported incoming xref targets their interiors. The Tribok comparison immediately preceding the span sets the flags consumed by the following JNE at `0xA9808`. The gate preserves RAX, RFLAGS and RSP before replaying both original MOVs exactly once and returning to the first undisplaced instruction. The other two continuations begin at the following comparison. The native stubs make no calls.

The loader validates the hash, exact pristine span and continuation bytes, and exact live span, then registers all three spans together. This version is hash-bound. The instruction bytes alone do not establish record layout, timeout semantics or placement inside a full-crew branch in another DLL. A mismatch disables the affected patch group. If executable publication has already begun, dormant stubs and their zeroed gate stay alive until process exit. APIShared's engineering provenance detours are at the function entries and do not overlap the three spans.

For a new native image, trace the complete and incomplete crew branches, confirm both counter writers and the timeout reader, verify manager and slot arithmetic, decode the spans and continuation, recheck direct/indirect entries and installed Extender/Fixes/APIShared sites, then run the executable stub fixture and the build/burn/rebuild reproduction.


### Fatal fire damage

The same DLL hash also pins the fatal non-Lord branch of the unit fire damage function at `0x192400`. The half-open span `[0x1925DB, 0x1925EE)` is `B804000000 6689BB24090000 668983E4060000`. Its continuation is `418D41F7`. The direct branch at `0x19255A` and the unwind record both point to the span start. The span has no incoming interior target. The Extender fire damage hook is upstream at `0x1924B0` and changes the damage input. The new hook acts after the final health decision. The eight crew-bearing types all select the default conversion to type 2.

At the hook, RBX is the victim record anchor and R9D is its type. The stub uses module base plus `0x67E8400` for the unit manager. Unit IDs must be positive, below the manager's next ID and below the physical 10000-slot limit. Each native record anchor is manager plus ID times `0x490`. The count at `+0xA0C` bounds the 16-bit IDs at `+0x96C` and 32-bit global IDs at `+0x974`. Counts above the audited per-type capacity are rejected. The dismissal marker at `+0xA48` preserves Vanilla's exclusion for dismissed machines. Each engineer must be live, match the global ID and owner and be in state 5 or transitioning to 5 via packed state `0x0005006D`.

The only added write is `AliveState.MarkedForDeletion` at the engineer anchor plus `0x6E4`. Vanilla processes deletion at `0x1869C0`. The stub preserves registers and flags, replays the three original MOV instructions and resumes at the LEA. The fire conversion, effects and sound use the original instructions. The site has its own registry claim, transaction and activation word. Both groups read their own activation word. BugfixesAndQoL sets each word from the global mod switch and the corresponding synchronized host option.

For another DLL, verify the fatal branch, table coverage, dismissal and mounted-state contracts, record layout and native deletion pass. Recheck the span, continuation, unwind entry and all native-site owners. The same byte sequence alone does not establish those contracts.

## Area demolition: native and protocol contracts

The default-on local AreaDemolition feature retains the audited Vanilla eligibility,
refund, linked-building, wall, pitch, dug-moat and decoration contracts from its
standalone prototype. Full RVAs, layouts, immutable-body checks, live Fixes refund
recognition and protocol6 semantics are documented in
[src/AreaDemolition/UpdateToNewDLL.md](src/AreaDemolition/UpdateToNewDLL.md).
Packet registration and authenticated execution are independent of local UI settings
and optional native/presentation initialization. Unknown native contracts disable
area commands while preserving Vanilla input and deterministic channel identities.

## AI harassment recruitment readiness

Owner: `SiegeCrew.AiCrewReadinessPatch`. The existing default-on synchronized
`EnableSiegeCrewDuplicationFix` and the global mod switch control its own activation
word independently of the timeout and fatal-fire groups. No tick callback, managed
native callback, new setting or save data is needed. Previously stranded reserves
are not automatically repaired.

Reference DLL SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Exclusive half-open span `[0x2EECC,0x2EEDB)` in deployment function `0x2ECD0`:
`428B8C2BE4E67903 33FF 83F908 7C0A` (8+2+3+2 bytes). Continuation at
`0x2EEDB` is `8BCF`. The displaced JL targets `0x2EEE5`; rejection targets
`0x2F059`, the epilogue which restores RSI, RDI, R14 and R15 before R12.
`0x2F06D` is not a valid rejection target at this point. The upstream branch at
`0x2EDE5` enters the span start; no native direct branch or baseline cross-reference
enters its interior. APIShared's quota span at `0x2EDC7` may also jump to this start.
Fixes' delayed order at `0x2EFCB` is downstream and does not overlap.

Entry: R13=image base, RBX=owner*0x583C, EBP=owner, RSI=one-based reserve tribe ID,
R14=RSI*0x688. Other registers remain live. The added native scan preserves every
used GPR, flags and stack; it uses no SIMD or calls. Dormant and successful paths
replay all four displaced instructions once, preserving the original index branches.
Rejection has no writes and leaves the machine index, tent creation and normal
order untouched for the next regular AI invocation. The full group must be ready;
Vanilla's prerequisite remains two members. Extra members are validated too.

Hash-bound data: tribe manager `0x7CC6720`, stride `0x688`, valid IDs1..4499;
unit manager `0x67E8400`, stride `0x490`, valid IDs1..9999 and below nextID at manager+0.
Tribe anchor fields: owner word+0x2C, global dword+0x34, life word+0x40,
member count word+0x5C,625 membership-bitmap words+0x60. Unit anchors use life+0x6E4,
type+0x6E6, owner+0x6EE, global+0x6F0, death marker+0x8F8, main state+0x918,
tribe ID+0x930, tribe global+0x93C, recruitment flag+0x9CA and native role+0xA82.
The native role22 is distinct from AI tribe storage role165. Stored reserve tribe
global is `0x379FB5C+owner*0x583C`; machine index is `0x379E6E4+owner*0x583C`.
A live same-owner Engineer with nonzero identity, matching reciprocal tribe ID/global,
role22, no death/recruitment marker and idle main state0..2, ordinary movement101 or guild waiting105 is ready. The entire
bitmap including tail and declared count is checked without writing it.

There is no semantic fallback on another DLL: matching instruction bytes cannot
establish recruitment semantics or the audited layouts. Unknown hash, occupied span,
byte mismatch or installation failure leaves this independent group logically off.
For updates repeat recruitment `0x1819D0`, order15 `0x11E960`, engineer handler
`0x14AED0`, converter `0x195D10`, deployment/counting audit, incoming-edge and
foreign-span checks. `tests/SiegeCrew.Tests` executes the production emitter with
ready, pending, stale, dead, foreign and inconsistent groups, register/flag sentinels,
both index branches and activation combinations. `Testmods/AiSiegeCrewTest` owns
live simulation scenarios; it seeds only disposable fixture recruits and calls the
ordinary AI routine, retaining real placement, pathing, delayed commands and building.

## Automatic crew binding protection

Owner: `SiegeCrew.AutoCrewBindingPatch`, controlled by the existing synchronized
`EnableSiegeCrewDuplicationFix` and the global master switch. A fourth independent
activation word and one APIShared claim cover all eight sites together. Hash,
pristine bytes, first continuation instruction, live bytes, actual displacement
length and published return jumps are validated through the common installer.
A conflict disables this group without disabling timeout, fire or recruitment.
The native contract is the same FBCB9319 image pinned in the preceding crew sections;
there is no semantic fallback for an unknown layout.

| Device | Site/bytes | Continue | Skip candidate | Candidate anchor |
| --- | --- | --- | --- | --- |
|Catapult|0x15258A/15|0x152599|0x152681|R11-0x8F8|
|Trebuchet|0x153AFA/15|0x153B09|0x153BD6|R11-0x8F8|
|Mangonel|0x154DBC/16|0x154DCC|0x154E94|R8+R9|
|Tower|0x15F278/15|0x15F287|0x15F34A|R11-0x6E6|
|Ram|0x16082A/15|0x160839|0x160907|R11-0x8F8|
|Shield|0x161549/15|0x161558|0x16161B|R11-0x8F8|
|Ballista|0x16221C/16|0x16222C|0x1622F5|R8+R9|
|Fire ballista|0x17224A/15|0x172259|0x172345|R11-0x8F8|

R8 is the unit manager and R9 the existing candidate ID displacement0x490.
Each complete span is CMP/JNE: type30, except command16 for the tower. Original
comparisons/branches run once before the activation check, retaining the cheap
rejection path for unrelated units. Additional checks use only RAX and flags,
both saved/restored, with no managed callback. Recruitment word+0x9CA must be0.
Main5/main7 and packed0x0005006D/0x0007006D are excluded as already assigned or
entering a crew. State8 remains legal because a late builder may need to join
the device which replaced its completed tent. Existing owner/capture, type,
distance and target-command rules remain Vanilla; no new same-owner restriction.
No direct entry exists in a span interior across the4478-function scan. Relevant
SE WorldDistance patches use displacement8FE, outside these spans. Fixes' speed
and delayed-command patches do not overlap these comparisons.

`AutoBindingTests` executes the production generator with all eight register
layouts, both original outcomes, all activation combinations, recruitment0/1,
free/approaching/bound/tent/entering states and full GPR/flag/data sentinels.
Already duplicated save crews are not reassigned on load. The supplied before/
happened saves and actual state6 re-binding trace are preserved as investigation
evidence, separately from implementation and live acceptance.

### Live acceptance, 2026-11-13

The supplied before save reproduces multiple live devices sharing the same
ID/global crew pairs with this option disabled, even when both engineers have
completed recruitment. The full correction ran the original save with Fixes'
harassment delay both enabled and disabled: ticks26607..37851 and26607..33490,
respectively, with zero new alias pairs. It also passed three native build/loss
cycles for each of ready crew, pending peasant and initializing engineer, with
both delay choices (18 cycles). The early single-tick probes use speed5 so a
Unity scheduling delay cannot be mistaken for unchanged native recruitment.

Evidence under workspace `.work/a/ai-save/001`: `before-off-long/0fdab722af38`,
`full-fix-before/724fd1bda2f0`, `full-fix-no-delay/fe73177fd4ee`, and the six
successful scenarios under `cycles` (the slow-engineer delay-on run is
`a62fa0b84246`; its earlier timing-fixture failure is not an accepted run).
The readonly save inspector checks serialized identities and CRCs independently.
All installation/settings/save rollback checks must pass before calling a run
complete. These tests do not establish real multiplayer acceptance or repair
already duplicated crew in the happened snapshot.
The happened save was separately observed from tick32244 to72295 with all four
production gates active. Its initial duplicate pair was detected; no new alias
pairs appeared and no observer errors occurred. Existing stationary role22
workers and the consequences of old assignments were deliberately not repaired.
Evidence: `.work/a/ai-save/001/happened-on/edf82879dae6/LogOutput.log`.

## Siege ammunition signed-word contract

On native SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2, the two SDK bytes r_StoneAmmoLeft/r_StoneAmmoStacksLeft (unit offsets 0x35E/0x35F) form a signed Int16 at native manager + ID*0x490 +0x9BA. Catapult 0x1520D0 tests AX and takes JLE at 0x15311D; trebuchet 0x1535F0 does so at 0x1541DA and 0x154381. Native refill 0xD55B0 uses MOVSX at 0xD5651. Fair restocking therefore caps each device at 32767, rejects a raw value above that bound for the complete operation before billing, and preserves large shared package amounts for multiple devices. No automatic legacy-state repair is performed.

## Multiplayer main Keep flag (2026-11-20)

- Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. The two main flag creation branches in `0x94350` read the same view global at `0x60AD40C`. The hook spans `[0x95B7A,0x95B89)` (instruction lengths 6,3,3,3) and `[0x95EEE,0x95EFD)` (6,3,6). There are no incoming direct branches into either span. Continuations are respectively `je` and `mov r10d,r12d`. The following direct calls at `0x95BFD` and `0x95FAC` go to the allocator at `0x9B2B0`, with no intervening calls. ESI carries the same player ID passed as both source owners.
- Both native callers use a seven-tile X anchor with view-0 micro-position (7,0). Only these two reads are replaced in admitted multiplayer. SP and editor replay the original camera load. The wrapper preserves Win64 volatile registers needed after the read and restores flags before replaying the remaining instructions.
- Optional rotation consumes the originating player on the calling thread in the Extender's projectile pre-event. It validates a stationary `Flag3` with matching source owners and the exact view-0 anchor before selecting the corner of the live keep's actual footprint. The native direction field is the UInt16 at `GameBuilding+0x92`, stride `0x32C`. The sprite variant is independent.
- Both constructor arguments are changed before native record creation and tile attachment. Delayed MP verification reads the resulting coordinates and tile identity. Saved flags already in the loaded projectile state are untouched; a recreated main flag uses the same pre-spawn path. The native checksum implementation and save data format are unchanged.
- Recheck the two full callers, all inbound edges, original byte arrays, loaded view-global addresses, Extender/other hook overlap, keep direction and flag allocator pre-event ordering on a DLL/Extender update. See the [native flag audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/KEEP_FLAG_ROTATION.md).


## Multiplayer autosave during pause

Native reference SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The permanent native-only hook covers `[0x1F76D,0x1F780)` (6 + 7 + 6 bytes)
in the autosave scheduler, after the wall-clock test and before either
timestamp write. The containing function has one caller and no branch to
the interior of this span. The normal path replays both timestamp stores
and the RIP-relative network-state address before resuming at `0x1F780`.
The early path uses the original epilogue at `0x1F7D0`. The host check is
upstream at `0x1F72E`. The runtime option publishes an enable DWORD to the
trampoline. While disabled, it branches directly to the three displaced
instructions, bypassing both the pause and pending-save tests. This hook
does not alter execution or serialization of existing save commands.

The pause DWORD is at `0x366A0F8`. Pending save commands use opcode 39,
the status convention and 500-slot layout read by the dispatcher at
`0x21EE0`, and the queue origin at network-state offset `0x370BF0`.
Revalidate the layout, queue status, register liveness, RIP-relative replay
and all branch targets before enabling on another game image. Paused frames
change no timestamps. When active, an existing pending save covers any
newly expired interval and only the wall-clock timer restarts.
An unknown image or foreign bytes leave Vanilla behavior active.
## Occupied wall demolition

Reference DLL SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The feature binds to this image because its checks depend on the calling registers, grids
and the two interior branch targets.

- `0x79F84..0x79F98` displaces 6/8/6 bytes. The wall owner and empty structure layer
  have already been checked. Replay wall selection and pending-removal test. A pending
  removal continues at `0x79F98`, a Vanilla decision at `0x7A044`, and an enabled decision
  at `0x7A058`. Fixes' moat hook at `0x7A047` remains on the Vanilla route.
- `0x63735..0x63758` displaces 4/8/8/9/6 bytes. EDX still holds the actor just before
  the displaced LEA replaces it. The alternate native callers at `0x62460` and
  `0x62AB0` pass zero. Bypass the occupied rejection only for a valid actor, packed
  tile, wall flag, zero structure and matching owner. Replay the original pending-bit
  clear and occupancy comparison. Native continuation is `0x63758` (remove) or
  `0x63842` (return). The Extender entry detour at `0x63700` remains upstream.
- Native layout: tile manager in RCX, packed tile in RDI. Tile flags at `+0x898400`,
  structure words at `+0xB0BCA0`, and owner bytes at `+0xE1AFE0`. The owner is
  one plus the low three bits. The ordinary Chore and authenticated area operation
  both pass the actual player ID and retain their Vanilla refund paths.

Re-audit the complete functions, direct and indirect entries, three native callers,
packed layouts, spans, branches and live RedBird displacement before changing the
reference. A mismatched or occupied site leaves the feature unavailable. In multiplayer
the APIShared simulation agreement requires both sites to be available on every peer,
then the common host setting is frozen for the mission.

## Projectile trails and Standard afterimage replacement

The projectile-trail observer is hash-bound to CrusaderDE.dll
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The exclusive entry at `0x9BFC0` displaces 5/5/1/4 bytes. It verifies the
prologue, the bound load at `0x9BFCF` and the sole call at `0x9FED0`.
For supported arrow and bolt source types the Standard rule can return
zero on the restored entry stack before the original allocation. The
caller ignores the return and reloads the current slot before ordinary
flight update. All other paths replay the prologue and resume Vanilla.
The type-5 smoke producer has a separate entry.

The trampoline reads the signed source slot at `0x8F8C30`, projectile
stride 0xE8 and type word at record +0x3E. Time comes from the monotonic
map tick at `0x3665F58`. Sprite sub-tile offsets are the two signed
words at +0 and +4 in the 8-byte entries at `0x2DB520`. A different DLL
needs an audit of those values, the entry span and the caller contract.
An entry-only pattern cannot establish those contracts.

APIShared owns the multiplayer admission and native restore boundaries.
BugfixesAndQoL owns the hook, renderer and presentation clock. Run the
[archived acceptance results](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/EXTREME_TROOPS.md#archived-projectile-trail-results-mod-integration).
Remove the old standalone renderer before using this feature. See the
[effect allocation audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/EXTREME_TROOPS.md).

## Wall deposit restoration

BugfixesAndQoL 1.0.240 replaces the standalone Deposit Restoration test mod.
The archive identifier `DepositRestorationTest_Serp`, entry `covered-deposits`
and schema 1 remain stable for existing saves and editor maps. The integrated
F10 probe is documented in [MakeDesync](../Testmods/MakeDesync/USAGE.md).

The fix uses the audited hash
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The packed tile manager is at RVA `0x405EDB0` and its logic grid starts at
manager offset `0x898400`. Its 320,800 entries and the native wall and ore flags
must match the Extender's definitions. A new image needs a tile layout audit
and revalidation of every writer and continuation. Matching code patterns
alone cannot establish the manager or grid layout.

| Site | RVA | Displaced bytes |
| --- | --- | ---: |
| ManualPlacement | `0x6F55D` | 20 |
| AiPlacement | `0x6CB85` | 15 |
| Bulldozer | `0x63775` | 14 |
| PlayerDefeat | `0x71F0D` | 16 |
| DirectClear | `0x71FF3` | 21 |
| AreaDamage | `0x7E15A` | 19 |
| AttackDamage | `0x7ED20` | 18 |
| AreaClear | `0xED990` | 15 |
| BuildingPreparation | `0x6D711` | 20 |
| BuildingFootprintReplacement | `0x5D78A` | 15 |
| StructureFootprintClear | `0x638D3` | 19 |
| WallUndo | `0x63F25` | 15 |
| RockPlacement | `0x6D4B1` | 19 |

At library load the original bytes, displaced lengths and live spans are
checked. A foreign patch or unsupported layout disables this feature. The
known Fixes AI stair hook at 0x6CCC8 and the moat replacement hook ending at
0x5D783 lie outside the deposit spans. Check the whole span and its incoming
branches when auditing an update. See the native baseline's
[wall deposit audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/WALL_DEPOSIT_RESTORATION.md).

## AI market pending-demand correction

The functional owner in `src/AI/Market` and its hash-bound producer, stock,
ammunition, save and repair contracts are documented in
[AI market native contract](docs/AiMarketNativeContract.md). The maintained
production-linked logic and native ABI fixtures live in `tests/AiMarket.Tests`.
Dated diagnosis/acceptance evidence remains under `Findings/AiMarket`.

## In-game multiplayer save loading

`src/Multiplayer/SaveLoading` owns the migrated coordinated return. It changes no
native address or save format. `LoadBarrier` validates and edits the actual managed
`Director.runSimTickTest` loop admission/backedge before its first running thread;
published hooks remain process-lived. Disabled preferences never request parking.
Other managed boundaries are validated against the selected real game assembly:
Director callback/start methods, multiplayer frontend state and lobby completion,
the original single-file save-CRC sender, and public MP save/header/requester members.
Vanilla still loads through DLL_LoadMapToPlay (reference RVA 0x84AC0), registers
and remaps humans, and owns the final synchronized simulation start. The mapped
save header selects cooperative refresh. See the current native baseline's
LOBBY_SAVE_LOADING audit, the production-linked tests/MultiplayerSaveLoading.Tests
fixtures and docs/MultiplayerSaveLoadingTesting.md. No new direct RVA access exists.
## Attack Here target mode (2026-11-29)

Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
`AttackHereModeCode` owns four exclusive inline spans. The hook at `0x90729` (20 bytes, continuation `0x9073D`) runs after ordinary mode-5 admission. When toggling off, it jumps to the original zero-result epilogue at `0x9075B`. The hook at `0x905BA` (17 bytes, continuation `0x905CB`) replays the call to `0x199B50` before changing the cursor. Building and wall hooks at `0x8FA31` (16 bytes) and `0x8FC08` (18 bytes) follow the accepted calls to `0x199C00` and `0x199B70`. The building replay retains the targets `0x8FA41` and `0x8F9DE`. Wall feedback continues through `0x11C490` and then `0x8FC1A`.

Only mode 5 is reset. The native stores match the accepted ground branch: `0x67E8414` and `0x67E8410` are 32-bit saved and current modes and become 1. Cursor image `0x60AD548` becomes 0 and resource `0x60AD54C` becomes `0x6B`. Selection, Chore arguments and unit records remain Vanilla. No pattern fallback is used because four control-flow contracts and their shared cursor layout must be verified together. Re-audit incoming targets, displaced instructions, RIP-relative operands, conditional branches, both command buttons and actual backend relocation on a new native hash. Run `tests/AttackHereMode.Tests` with the canonical DLL path. Unknown hash or reference/live mismatch disables only this fix.

## Tower weapons on occupied towers

Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
`TowerWeaponPlacementPatch` owns four exclusive spans in the local input function `0x90CD0`: mangonel hover `0x90DF0` (16 bytes), mangonel click `0x90E8D` (15 bytes), ballista hover `0x90FFB` (16 bytes) and ballista click `0x91098` (15 bytes). Each span starts with the unit occupancy compare of the tile under the cursor and its JNE. When enabled, only the JNE is skipped. The following Vanilla compare overwrites the flags. Chore 42 (handler `0x138D0`), which places the weapon for all players, has no occupancy check. The brazier has none either and needs no hook.

There is no pattern fallback. A different hash or foreign live bytes leave the feature inactive and log an error. For a new DLL, re-audit both weapon branches, the displaced instructions and incoming jumps, and confirm that the Chore still receives the building begin tile plus 2 on both axes instead of the tile under the cursor. See `TOWER_DEVICE_PLACEMENT.md` in the native baseline. In-game check: `Tests.ps1 run -Test SP-tower-weapons`.

## Ruin terrain side

Native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The dirty tile graphics pass at RVA `0x65830` selects `GM_TILE_RUINS`
at `0x65D3C` and stores it in the main GFX grid at `0x65D44`.
A successful ruin selection bypasses `0x650C0`'s missing-ground pass
because main GFX is already populated. The latter normally supplies
the default pillar graphic `0x90000`. In the affected flat bank, the
renderer at `0x41D60` sees a nonzero side height but obtains pillar GFX
zero, so there is no side sprite under the ruin.

The exclusive span `[0x65D3C, 0x65D4B)` replays the original three
instructions. It takes TileManager in RBX and the validated packed tile
in RDI. For one visible step from ordinary base height it supplies the
default pillar graphic only when absent. The referenced manager offsets
are Height `+0xD7E5A0`, DefaultHeight `+0xDCCAC0`, ShowHi `+0xEB7A20`
and PillarGFX `+0x4EC680`. This derived render surface is rebuilt after
load and camera changes. The feature uses the existing client-features
gate and has no simulation or archive contract. The span and field
layout are hash-bound. A different hash or foreign live bytes leave the
hook inactive and emit a feature-local error.

## Map ping radar lookup

The map-ping feature reads radar state for SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. The radar object is at RVA `0x3496220`. `DLL_RunTick` calls the radar pass at `0x86B9B` with that object. The pass at `0xF5A40` writes packed tile IDs to `*(radar + 0x70)[row * width + pairColumn]` and writes the image with an inverted texture row and two pixels per pair. `0xF6F80` initializes the width at `+0x44` and allocates 0x271000 bytes. `0xF6F20` confirms the row/column lookup with X divided by two.

The managed capture runs after `DLL_RunTick` before the engine monitor is released and joins the exact buffer projected by `GameMap.ApplyRadarMap`. The capture validates dimensions, packed tile ID decoding, and independent projection samples. The mod does not call RadarClicked or patch the native pass. Unsupported hashes, invalid samples and incompatible managed code leave the world marker available and omit the affected radar projection. There is no pattern fallback for the read-only structure.

For a new DLL, re-audit the radar pass and lookup allocation, the packed tile ID contract, both colouring branches, texture orientation, camera rotation, zoom and the managed buffer handoff. Compare world and radar points on a fixed map before accepting a new hash.

## Adapted reload and pending AI stone

APIShared 0.108.0 takes responsibility for the two admission sites and the
single and group executors while ammunition effects are active. Keep the
D5791 observer for original execution. Adapted requests use RequestingStone
before the equivalent write. Only known automatic callers provide a unit
origin. Recheck the caller whitelist in both mods. Save rows keep the same
layout. Package, goal and material cost must agree, including non-ten prices.
Fair recharge sends permanent settings and global IDs. Resolve live quotes
on each peer after authenticating the operation and before spending stone.

## Gate and drawbridge damage

Since 1.0.279 the mod registers DrawbridgeProtection (namespace
APIShared.Modifiers) during library load. Only host activation and confirmation
remain here. Never patch 7EE6B. See APIShared UpdateToNewDLL, 7EE5E.
Run EffectAcceptance.gate alone and EffectAcceptance.gate-bridge with this mod.

## Optionaler Werkstattbedarf beim KI-Einkauf

[Entwurf und Prüffälle](docs/WorkshopTrade.md) · `WorkshopTrade.cs` · bestehende Marktentscheidung 0x3EC90, kein eigener Detour.

Beim DLL-Wechsel zusätzlich zum Marktvertrag den Aufruf 0xCEB10 (Preis in Gold für Spieler, Ware und Menge über den PlayerManager) einschließlich Mengenpreis und APIShared-Preisänderungen prüfen. Der Vergleich nutzt das unveränderte Referenzabbild. Zur Laufzeit den regulären Einstieg aufrufen, damit aktive Preisregeln greifen. Fehlt der Nachweis, keine Zusatzkäufe zulassen. Das Multiplayer-Agreement muss bei aktivierter Option dann scheitern.

Interne AIC-Basis 0x404C950, Schritt 0x5E4, sell_all1 bis sell_all15 bei +D8 bis +110. Verkaufszuordnung aus der Tabelle bei 0x2CEC90 gegen 0x3EE10 nachprüfen, insbesondere Weizen mit Fixes und Eisen im Standardzweig. Im Spielerblock die Felder +4D0 (Bestand), +2A70 (Bestellung), +38EC (Holznotfall), +38F0 (letztes Aufgebot) und +3974 (regulärer Kauf) erneut zuordnen. Das kurz belegte Feld muss bei Rückkehr aus 0x3EC90 entweder verarbeitet oder noch unverändert sein. Bei Teilkäufen oder asynchronem Lesen diesen Vertrag neu entwerfen. Testfälle mit fremder Bestellung, Mangelquelle 0x2ADF9, Verkaufssperre, Teilbudget, Save und Resync wiederholen.
