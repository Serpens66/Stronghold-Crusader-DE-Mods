# Gatehouse capture and true unit life [Scope: Vanilla + mod integration]

Native SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Evidence: semantic SQLite function/call/xref exports, complete native handler disassembly, installed SE GameUnit metadata and installed RedBird implementation. Function role names below are probable; byte offsets and shown branch/data relationships are confirmed statically. Gameplay consequences remain unverified until an actual game test.

## Complete feature flow

- Large stone `A5320`, small stone `A57F0`, wooden `A5C80` updates reach common handler `B73D0..B7CE5` (2325 bytes). Full pristine function hash `F73E9FF6F69D9EC1ECD59D528BC6D4861739F54E0A9C59C6E6BAD91369FA57C8`.
- Capture starts when the building-pass counter at RVA `0x3A0FA28` modulo 10 equals the signed DWORD at gate record offset `+0x104` plus 5, modulo 10 (`B7401`, `B7453..B74A0`). The DWORD includes `r_RandomShort` and the adjacent word. Footprint helper `69850` supplies rotated gate tiles; the handler follows each tile's native unit chain, using signed one-based unit game IDs. Capture's `B7549` predicate tests only a nonzero unnamed 16-bit field at `GameUnit+2A0`; it does not test life/death/health.
- Owner/type scoring calls `112540`. An original-owner ally blocks hostile capture; otherwise player scores 1..8 choose the strict greatest score, retaining the earlier player on ties. The handler writes captured-player/open state and calls `C5300` for linked gate/drawbridge coupling. Original owner is not replaced. `89F40` consumes capture state for manual HUD control. Capture/path access consumers include `E2610/E2F60`. The later automatic-close branch already has a separate AliveState check and is not changed.
- Melee death writer `199110` reduces health and sets the low-word death marker while AliveState can stay IsAlive. Death animation/corpse handling in soldier dispatcher `13F540` and alternate unit handler `12B980` eventually sets MarkedForDeletion. Unit update dispatcher `182B00` then reaches `1869C0 -> 186AD0 -> 186AF0`, unlinking the tile chain and clearing the record. This explains why capture's original chain traversal can count a visible corpse until removal.
- Melee target selection `195170` and ranged/current target validation `18E9A0` directly combine AliveState IsAlive with zero death marker. Candidate helper `188A20` also excludes death-marked targets, with additional combat-specific type/team/range rules. AI order routine `122800` uses the same life combination; tribe cleanup `1261F0` removes death-marked members independently of their still-active AliveState.
- There is no established universal callable native life function. `199D50` checks a limited animation-state interval; `19B180` excludes particular unit types; `1867A0` is an attacker/victim applicability check. None is a substitute for the confirmed inline life predicate.

## Interop field map

GameUnit record size `490`; API arrays are zero-based and lookup IDs are one-based. Combat uses manager-relative unit addresses at `id*490+6E4` for AliveState and `id*490+8F8` for death. Subtracting the same validated GameUnit base gives offsets `88` and `29C`. Multiple corroborating fields: owner `92`, health `3C4`, AI state `2BC`. Capture uses module displacement `67E8CFC`, which maps to `GameUnit+2A0`; it is distinct from the death marker.

Current installed SE 2.14.1 exposes public `r_AliveState : AliveState` (signed Int16, +0x88) and `r_IsKilledByProjectile : UInt16` (+0x29C), verified against assembly SHA-256 E5D78FDF2EA9701336C398F7D29410F206D141FC01AA8099F30C824E6AB8A0B3. Historical `N0000019A : UInt32` combined this WORD and the adjacent unrelated WORD; only the low 16 bits were tested natively. Current access uses the dedicated UInt16 field. The appended 2.14.0 migration audit remains historical provenance. APIShared.UnitAccess.IsReallyAlive mirrors this conjunction for reference and pointer views, null false. Health, animation, ownership, slot identity and applicability remain separate concerns.

## Capture filter boundary and compatibility [mod integration]

`B7540..B7552`: CDQE/IMUL/CMP lengths 2/7/9. `JE B75B7` remains outside. Complete handler branches and semantic xrefs include the `B75C2 -> B7540` backedge, no entry inside the span. RAX carries the extended unit ID, RDI the required slot displacement, R13 the module base, R14W the zero comparison. Both outgoing paths overwrite flags other than ZF before consuming them. All GPRs and volatile XMM0..5 must survive the managed call; TEST after wrapper cleanup drives the retained native JE.

SE scoring/capture hooks at `B757A/B790B`, Fixes farmer hook at `B7C39`, and APIShared later distance/timing/automation spans do not overlap. Canonical local Fixes source reviewed at commit `226e2e6960ad6f5992d4f5410d701161bb1cdc77`. Baseline SE provenance remains recorded in DATABASE_INFO.json; current fork/installed assembly are checked separately and not assumed equal to that older provenance.

Runtime installation is native-hash/layout/byte/backend guarded. Offline native and machine tests now belong to BugfixesAndQoL/tests/GatehouseLivingCapture.Tests; actual gatehouse, save/load and real multiplayer acceptance require gameplay evidence and must not be inferred from successful installation.
## Gameplay log evidence, 2026-10-07 [mod integration]

The user reports successful in-game capture testing. The relevant BepInEx session ran approximately 22:28-22:33 with Fixes 1.25.1.0 loaded, in MapEditor. A later 22:34-22:36 session contains no GatehouseLivingCaptureTest markers and is not evidence for this hook.

- 22:28:57.704: READY confirms native hash, expected interop offsets and exactly 18 displaced bytes with RedBird 1.5.0.0.
- 22:30:27.274: CONFIRMED proves actual hook execution after startup cleanup; unitId=3/globalId=15 has IsAlive and deathLowWord=0.
- 22:30:48.415: FIRST_EXCLUSION records the same unitId/globalId with IsAlive and deathLowWord=1, driving the original JE to skip it.
- No Error/Fatal log entries or gatehouse callback-error markers in that session; application exit is logged normally at 22:33:31.145.
- The early 22:28:49 native crash-handler dump is a roughly 47 MB null-read report with Mono frames, matching the documented startup false alarm. It precedes hook installation; the session continues through gameplay and normal exit.
- Separate warnings concern map archives, Lua unload state and ImGui exports. The log provides no link between those warnings and the gatehouse filter.

This establishes execution and exclusion of a death-marked IsAlive unit alongside Fixes, together with the user's positive visual test. It does not independently establish every gatehouse variant, save/load or real multiplayer acceptance. Previous statements that gameplay/Fixes acceptance remained wholly unperformed are superseded by this limited evidence.

## Main-mod integration, 2026-10-07 [mod integration]

The tested capture filter is integrated into BugfixesAndQoL with default-enabled host setting EnableGatehouseLivingCaptureFix, gated by EnableMod. Static runtime/delegate/transaction roots survive startup cleanup. LibraryLoaded installs once; settings update an atomic data flag, preserving Vanilla when inactive. No timer, scan, hook repatch or normal teardown is introduced. Emitter/native definition/decision and installation/callback error boundaries were compared directly with the testmod before removal; only namespace, activation and diagnostics change. The integrated production sources pass the same 648 actual RedBird machine cases and additional activation/reactivation checks. Host/preset tests cover missing keys, stored false, client lock and host synchronization; reset and UI placement are statically checked. One execution confirmation remains at Info; installation details are Debug-only; per-unit logs are removed. In-game acceptance of this integration and real multiplayer are still pending, independently of the successful original testmod gameplay evidence above.

Integration installation completed: BugfixesAndQoL 1.0.176 (assembly 1.0.176.0), all driver regressions passed, 48 installed package files match local hashes. Standalone testmod removed; backend tests and comparison remain in BugfixesAndQoL/tests/GatehouseLivingCapture.Tests. Installed/local APIShared match A1B08496BEE16EDCACB66B657BD342168F6B74B7F0508BF7F0ABC02F964A2DB1 following the other chat's dependency build. Main-mod gameplay and real multiplayer acceptance remain pending.

## Script Extender 2.14.0 field contract review, 2026-10-08

Native SHA-256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Installed SHCDESE.dll SHA-256: 9ED67A9B1242FA7B35EFCCD9730BDA967197332F728E47ADB2760FDAE04A28B7;
source commit 5049b5d051d0face848cc2eb098db1fedf5451a7.

The former GameUnit.N0000019A UInt32 is now split into r_IsKilledByProjectile
(public UInt16, +0x29C) and a separate WORD at +0x29E. The name is misleading:
the complete death/life audit above and damage routine 0x199110, called from
melee path 0x195170, establish that melee death also writes this marker to 1.
Use the term death marker; no inference of a projectile cause is valid.
APIShared.UnitAccess.IsReallyAlive retains AliveState.IsAlive AND marker == 0.
The adjacent WORD, health and animation do not add conditions to this predicate.

GameUnit.r_ControllableForPlayerId is now public UInt16 at +0x92; the old
N00000569 byte is removed. Consume the complete field directly. Where the
native caller uses MOVSX WORD, convert through unchecked((short)control).
Identity comparisons preserve all 16 bits. Unit size remains 0x490, and
r_SpawnedForPlayerIndex is now public UInt16 at +0x7C. Historical assembly
descriptions above retain their original provenance; these are the current contracts.

## 2026-12-16 two-peer delayed capture acceptance [mod integration]

The isolated Saladin fixture binds the capturing unit to the siege Assassin
tribe at the native Pre notification. In local paired run 282 (APIShared
0.94.1, BugfixesAndQoL 1.0.265, Fixes 1.31.1 and Pathfinding 0.1.27), capture
was published at map tick 805, native repair began at tick 808 while the Post
callback was pending, and Post ran at tick 809. Both peers observed the same
change of tribe leader, one accepted order to the same next gate, and passage
through the captured gate after repair. The repair trigger was a discrepancy
in a test-owned counter. The separate ground probe spawned after repair.
All seven synchronized observations matched. Evidence lives in
`.work/a/paired/282/result.json` and the matching host and client excerpts.
