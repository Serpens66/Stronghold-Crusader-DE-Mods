# Native update contract: Pathfinding

Momentaufnahme vom 07.11.2026, zusammengeführt aus den `UpdateToNewDLL.md` von MoatMove und BugfixesAndQoL. Verträge, RVAs und Herleitungen gelten für den dort genannten Native-Hash. Datierte Abschnitte sind historische Nachweise und nennen die damaligen Besitzer (MoatMove, BugfixesAndQoL). Heute besitzt Pathfinding alle hier beschriebenen Hooks und Verträge. In den Abschnitten unter „Aus MoatMove“ liegen Pfade `src/...` jetzt unter `src/Engine/...`; die DLLs heißen `PathfindingAnchor.dll` und `PathfindingAssassin.dll`.

## Wegdaten beim Kartenstart und Laden

Auf FBCB9319 kann die erste Besitzersuche vor der ersten Einheit liegen.
Bei einem neuen Spiel und nach dem Laden den ersten Aufbau der Spielermasken
vergleichen. Die Richtungsbytes bei 0x51890D0 können sich zwischen den ersten
beiden Simulationsschritten ohne Kachelmeldung ändern. Die erste vollständige
Messung vor dem normalen abschnittsweisen Vergleich beibehalten. Im Koop auf
AcrossTheStream den Weg 401,136 nach 401,137 und die Gegenrichtung kontrollieren.
Siehe DIRECTION_FINALIZATION.md und die Startfälle in AnchorIntegrationTests.

## Eigentümer in diesem Mod

Die nativen Befehls-Hooks gehören `UnitCommands`; die verwalteten Publisher-Grenzen gehören `Core/TribeCommandDispatchBoundary`. Der Engine-Provider (`src/Engine`) installiert selbst keinen Hook. Nativer Fehlschlag schaltet das betroffene Teilfeature ab, Vanilla übernimmt. Neu seit der Zusammenführung: Ohne Grabenquerung veröffentlicht der Kern Bodenwege nur bei `+0x84 == 0` (`0xF4930`-Grabenmodus bleibt Vanilla, `GROUND_ROUTE_BUILDERS.md`), siehe `BuildEngineRoute`.

## Nachtrag 13.11.2026: Aufnahme-, Warte- und Ablehnungsverträge

Gilt ausschließlich für SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`;
installierte kanonische DLL, CURRENT.json und ausgewähltes DATABASE_INFO.json
wurden abgeglichen. Historische Abschnitte unten bleiben datierte Nachweise.
Neue Guard-Felder wurden zusätzlich gegen die **installierte** verwaltete Assembly
auf Sichtbarkeit, Typ und Marshal-Offset geprüft. Keine neue native Hookstelle.

`0x11B520` kann 1 liefern, ohne ein Mitglied aufzunehmen; ein alter AIState
101/122 bleibt dann erhalten. `SoldierTribeMoves.TryMoveSoldier` prüft nach dem
bestehenden `GroupMoveExclusion.TryClear` und vor dem Befehl daher folgende Felder:

| GameUnit-Feld | Offset / Typ | Zulässiger Wert |
| --- | --- | --- |
| `r_InterestingTodo1` | `+0x29A`, UInt16 | 0 |
| `r_IsKilledByProjectile` | `+0x29C`, UInt16 | 0 |
| `N000001F6_3` | `+0x40F`, byte | 0 |
| `N000000D8` | `+0x428`, UInt16 | 0 nach Markierungshelfer |
| `N00000573` | `+0x90`, UInt16 | ungleich 1 |

Zusätzlich gelten lebende Unit/Global-ID, passende lebende Own-Tribe/Global-ID und
Eigentümer, `IsReplanSoldier` sowie AIState ungleich 207. Die vollständig ausgeschlossenen
Belagerungstypen decken auch die nativen Sonderfälle mit Crew-Zulassung ab. Nach
dem Befehl wird die Identität erneut und der neue Walking-/Exit-Zustand geprüft.
Bei DLL-/Layoutwechsel den vollständigen Aufnahme- und Folgezustandspfad neu
auditieren; bloßes Umbenennen generischer Felder oder erfolgreicher Build genügt nicht.
Die Regression mit altem 101 scheiterte vorher; 101 und 122 bestehen nach Korrektur.

**Mod work, not Vanilla:** geeignete menschliche Soldaten erhalten aktive Gefahr-
Stop-/Fluchtbefehle; KI nur sichere Kostenwege in bestehenden Befehlen bis zu
separatem Zustandsaudit und Spielabnahme. Alte KI-Fälle werden beendet/bereinigt.
Die beiden Hostoptionen `FireWaitIndefinitely`/`PlagueWaitIndefinitely` (Default false)
betreffen ausschließlich eigene Routenwartefälle. APIShareds `MaximumWaitTicks=0`
bedeutet weiterhin kein Stoppen. Rückkehrfristen werden nicht verlängert;
Fristablauf eigener begrenzter Gefahrwartefälle bricht ab. Neue Aufträge, Tod und
Identitäts-/Eigentumswechsel lösen alte Wartefälle ab. Tick-basierte Rotation unter
unbegrenzten Wartefällen erhält deterministische Probeverteilung nach Save/Load;
keine Uhrzeitbudgets und keine Saveformatänderung.

**G8-Befehlsgrenze:** Nur mit aktiver Pathfinding-Engine und nachgewiesenem lebendem
Gruppeneigentümer blockiert `ForbiddenMoveTargets` ein verbotenes Ziel. Direkte
Bewegungen und neue Queue-Wegpunkte werden vor Auftrags-/Queueänderungen abgelehnt;
der Spielerwrapper erhält Tribe `+0x56C` zurück, das `0x196100` vor seinem Gruppenruf
schreibt. Vollständigen Wrapper-/Gruppen-/Queuepfad bei DLL-Wechsel prüfen.
Start-im-Verbot bleibt verlassbar, kein Ersatz-Endziel, keine globale Vanilla- oder
öffentliche APIShared-Semantikänderung. **Extendervertrag:** Alle Subscriber sehen
Pre auch nach `SkipOriginalFunction=true`; bei übersprungener Originalfunktion
gibt es **kein Post**. Deshalb darf die spätere `OnAnchorMoveHere`-Subscription
in diesem Pre weder Auftrag beobachten noch einen Frame beginnen. Post eines
akzeptierten Elternaufrufs muss auch nach verschachtelter Ablehnung schließen.
Tatsächliche beide Subscriber werden gemeinsam regressionsgeprüft.

Nachweise/Abnahmegrenzen: [OfflineImplementation](Findings/OfflineImplementation.md),
[OfflineHazards](Findings/OfflineHazards.md) und
[OfflineOptimization](Findings/OfflineOptimization.md).
Feuer-/Pestfreigabe, dynamische Höhen-/Wegeverifikation und Zweirechner-MP sind
weiter offen. G1/G2-Arithmetikkandidaten wurden nach negativem Nettokostennachweis
nicht produktiv eingebaut; ihre Offline-Hookspannen sind keine Runtime-Abhängigkeit.

# Aus MoatMove


Reference SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` (state 30.10.2026). Read
`CURRENT.md`/`CURRENT.json` of the native baseline and verify the installed canonical DLL before using any address below.
The engine checks the reference hash at startup (`ReportNativeLibraryVersion`, `requireCurrentVersion: true`) and does not
start on another DLL.

### Ownership

- The command runtime (`src/UnitCommands`) owns every command hook, detour and the pre-builder recovery inline hook
  that the engine provider code runs inside. Their addresses, resolution rules and the recovery machine contract are
  documented below ("Command engine ownership" and "Shared command runtime: address inventory and recovery contract").
  The engine (`src/Engine`) installs no hook of its own.
- The engine owns the entries in this part: the Fast command entry it calls, the fire scan, the Assassin single-route
  decision and the two failed-build replays. The anchor core (`native/PathfindingAnchor.cpp`) reads no game memory; it
  receives masks and starts from managed code.

### Fast command entry (`src/FastMovementScheduler.cs`)

Feature owner: the engine's Fast fallback (used when the anchor core is unavailable). The command runtime installs the
hooks at `0x196100`, `0x12BF0` and `0x11C3A0` (`PermanentCommandHooks.InstallTraversalCommandHooks`) and hands the engine
the originals.

| Entry | Reference RVA | Validated bytes and use |
|---|---|---|
| Player move entry | `0x196100` | `48 83 EC 48 48 63 C2 4C 8D 1D 12 06 B3 07` (`sub rsp,48h; movsxd rax,edx; lea r11,[TribeManager]`). A captured player move is replayed later through the original with all six Win64 arguments (signed bits kept). |
| Chore execution mode | `0x85F8FEC` | `int`, read only, when the target-order chore (`0x12BF0`) runs: `0` means the chore executes (not serialization), so the order counts as a player action. No pattern; hash-bound. |

On a new DLL repeat the audit of `0x196100` (command-state mutation, call into `0x11B520`), the chore path
`0x12BF0 -> 0x199C70 -> 0x11E960` and the global at `0x85F8FEC`.

### Fire effects (option AvoidFire, `src/FireRouteRules.cs`)

Feature owner: MoatMove fire route rules. Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(audit 29.10.2026). Read-only: the scan never writes native memory.

| Entry | Reference RVA | Pattern and derivation |
|---|---|---|
| Effect removal pass | `0xA2E60` | `RemovalPattern` (48 bytes, displacements wildcarded). `lea rdi,[rip+d32]` at +0x0F gives the effect manager (`0x2F7A680`); the pattern also pins `imul rcx,rax,0E8h` (record size) and `cmp word [rcx+rdi+3Ch],2` (state field). |
| Fire of a tile | `0xA02D0` | `LookupPattern` (50 bytes). `lea rdx,[rip+d32]` at +3 gives the per-tile effect list heads (`0x4CF23F0`, after the records); the pattern pins `imul r8,rdx,0E8h`, type `cmp word [..+3Eh],9` and the list link `movsx eax,word [..+32h]`. |

Record layout used: slots 1..5999 (`0xA2D80` relinks 0x19..5999, `0xA2E60` purges the active records of 1..0x18),
state +0x3C (0 = free, 1 = new, 2 = active: `0x9F960` moves 1 to 2 on the first update, 3..8 end the record;
Vanilla's search mask `0x9C6B0` counts `state == 2 && type == 9` only, and so does `FireRouteRules`), type +0x3E
(9 = fire, written by `0x9C120`, `0x9C450`, `0x9DCF0` through `0x9B2B0`), native tile id +0x60 (int; `0x9F5B0`
unlinks by it). Tile ids convert to coordinates with the
Extender's `GetTileVectorFromId` and are checked back with `GetTileId`. Both entries resolve through
`Shared.NativePatternResolver` (reference RVA first, unique executable-section pattern fallback); both `lea`
targets are decoded with `Shared.NativeInstructionOperands.RipDataTarget` and must lie in a writable data section
(`.data` on the reference hash), and the derived manager must lie before the tile heads by at least 6000 records. Any failure logs an error and registers no
fire rules; movement keeps working. The record layout has no second semantic source beyond these anchors, so
the feature stays hash-gated with the rest of the engine.

Fire abort and escape (`src/RouteReplanWatch.cs`, `src/FireEscape.cs`, audit 01.11.2026, same hash). No new RVA is
resolved at runtime; the following Vanilla facts are hard-coded and must be rechecked on a new DLL:

- **Damage only on the tile itself:** `0x99420 -> 0x9E030 -> 0x192400`; tiles whose flags (the command runtime's
  `tileFlags`) intersect `0xBA7001B1` (walls, raised, crenels, fords ...) take no fire damage
  (`FireImmuneTileFlags`). Vanilla has no flee behaviour; `0xDCE60` (+0x406) only makes a unit hesitate once
  before entering fire.
- **Soldiers:** `GameUnit.r_SelectionAllowed` (+0x2A0) is set by every military update routine and 0 for
  workers, civilians and firemen. Siege equipment is filtered by `eChimps` like Vanilla's group move
  `0x11B520` does. A fireman stopped in state 3 extinguishes from afar (`0x159C30 -> 0xC3C80`, no distance
  check) and workers treat a forced route end as reaching their job target (`0x188340`); both are therefore
  never stopped or re-planned.
- **`0x196280` (MoveToTile):** returns 1 when a route was published and 0 on failure; a failure (`0x199CD0`)
  keeps state, cursor and length but zeroes the route buffer, so MoatMove then stops the unit explicitly
  (target = movement start gives state 0 and length 0). The result is read from the Extender's
  `OnUnitMoveHere` Post (`ReturnValue`).
- **Escape targets:** `movementTargetAvailability != 0` and tile flags without `0x30`. Targets on unburnt pitch
  (`TilePropertyFlag.PitchTrap`, the logic grid bit 0x8 set by `0x59380`; a simulation bit, unlike the
  client-dependent display bit MiscDisplay 0x2000) or next to fire are only a fallback.

Soldier moves as Vanilla group commands (`src/SoldierTribeMoves.cs`, `src/RouteReplanWatch.cs`, audit 02.11.2026,
same hash; Extender APIs only, no RVA of MoatMove's own):

- **Why:** `0x196280` (MoveToTile) publishes a route but never sets the military walking state; `0x11B520`
  writes per admitted member `r_AIState` = 101, +0x342 = 0, +0x3A4 = 0, +0xEC = 0 before `0x196280` (122 with
  an exit route after a failed `0x196280`). A standing soldier moved by `0x196280` alone glides.
- **Command:** `IssueMoveHereCommand(tribe, x, y, false, 1, DefaultInSync)` equals the player move
  `0x8C5F0 -> 0x196100 -> 0x11B520(patrol 0, newOrder 1, flags 1)` without `0x196100`'s tribe +0x56C step. The
  move type is only tested `!= 0` (unit +0x78 marker counter). The result 1 does not prove a move (no admitted
  member, failed `0x196280`); MoatMove checks `r_AIState` 101/122 afterwards. Admission: AliveState 2,
  +0x29C/+0x29A/+0x40F/+0x428 zero, `r_AIState` != 207, +0x90 != 1, not types 40/41/61, types 39/77/58/59/60
  need their crew state (+0x3B0).
- **AI exclusion mark (+0x428, audit 09.11.2026):** only the AI order routines `0x11DD10`/`0x1245B0` set it, for
  their own next group order; tribe create/assign/unassign and player orders keep it, and only AI routines clear
  it (those two, and `0x126020` right before the plain moves in `0x3D840`/`0x3E070`). An AI soldier in its own tribe would therefore not be admitted.
  `TryMoveSoldier` clears it for the ordered soldier through APIShared's `Commands.GroupMoveExclusion` right
  before the move (simulation tick on every peer; hash- and layout-gated in APIShared, contract in its
  UpdateToNewDLL.md). The mark is not restored on rejoin: the AI rewrites the marks of its group before its next
  own order. `ResumeReplanGroup` repeats an order on the AI's own group and keeps the marks (the AI's selection).
  Recheck the field's writers and readers before keeping this on a new DLL.
- **Single-member tribe:** the slot is the commanded tile (`0xDA590` seeds it, `0xE1D30` accepts it).
- **Membership:** `0x11D370` (assign) and `0x123EA0` (remove) never touch state, route or targets; removing
  the last member deletes the tribe in the same tick (`0x1261F0`). `Create` is `0x119C00` (slots 1..4499).
  An AI soldier without a valid tribe gets a typed AI tribe from `0x118660` (call-site coverage probable).
- **Order tracking:** `0x11B520` writes the two-point order (`r_PatrolPoint1` leader tile, `r_PatrolPoint2`
  commanded tile, index 1, count 2) only with `newOrder != 0`; AI legs pass `newOrder 0`.
  `r_ObjectiveTargetTileX/Y` is not written. MoatMove therefore tracks the last move (`OnTribeIssueOrderMoveHere`
  Pre) and target order (`OnTribeIssueOrderWithTarget` Pre) per tribe and marks player moves inside `0x196100`
  (MoatMove's move hook, queue flags excluded) as plain.
- **Call site:** the simulation tick (`APIShared.Simulation.SimulationTickEvents`, before unit updates,
  `0x1261F0` and tribe AI) has no flood or slot scratch of `0x11B520` open; never call it from a
  `0x11B520`/`0x196280` Pre or Post handler.

### Assassin single routes through the anchor core (`src/AnchorRouting.cs`, `TryPublishAnchorSingle`)

Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` (see the [Assassin search branch in the native baseline](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/GROUND_ROUTE_BUILDERS.md#0xf4930-per-unit-route-builder)). No new RVA: the decision reads path-manager fields of the builder call already validated
for anchor publication (`+0x80`, `+0x84`, `+0x88`, `+0x94`) and the path region grid (`0x50EC690`, through
the command runtime's `pathRegionGrid`). In `0xF4930`, an Assassin request (`+0x88 != 0`, `+0x80 == 0`) with start and
target in one region runs `0xDA590` first; only its failure reaches `0xD9C40`. The core's ground route replaces
exactly that first search; `+0x94 != 0` (second pass through `0xDB650`) and different regions keep Vanilla. Recheck
this branch order and the four fields on a new DLL; the feature stays hash-gated with the engine.

### Failed ground builds (`src/GroundFailureProofs.cs`, installed by `FriendlyMoatTraversalProvider.InstallGroundFailureProofs`)

Feature owner: MoatMove (anchor core active). Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(see the [ground search failure audit](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/GROUND_ROUTE_BUILDERS.md#0xf4930-failure-path-and-the-state-of-a-failed-ground-search-audit-30102026)). Inside one group move a start in a proven-closed failure set
replays `0xF4930`'s ground failure path without `0xDAAC0`/`0xDA590`; the region gate (`0xE2F60`) and the direct
attempt (`0xF32B0` for profile 0, `0xF3060` otherwise) still run natively, once each, as in Vanilla.

| Entry | Reference RVA | Validated bytes and use |
|---|---|---|
| Region gate | `0xF49C2` | `41 8B D2 44 8B C8 E8 93 E5 FE FF 85 C0 0F 84`: `mov edx,r10d` (player), `mov r9d,eax` (target region), `call 0xE2F60`, `test`, `jz` (return 0 without writes). Called through the same address (a hook on it runs as in Vanilla's call); it increments `manager+0xC8`. |
| Profile branch | `0xF4A09` | `85 F6 74 7F E8 4E E6 FF FF 85 C0 75 7F`: `test esi,esi` (profile), `jz` to `F32B0`, `call 0xF3060`, `test`, `jnz` (success). |
| Direct attempt call | `0xF4A8C` | `E8 1F E8 FF FF 85 C0 74 81 FF 83 A8 00 00 00`: `call 0xF32B0`, `test`, `jz`, `inc [rbx+0A8h]` (success counter, replayed on a direct success). |
| Direct failure counter | `0xF4A2B` | `FF 83 AC 00 00 00`: `inc [rbx+0ACh]` (replayed). |
| Search flag | `0xF4A35` | `89 6B 7C E8 83 2F F1 FF`: `mov [rbx+7Ch],ebp` (0), `call 0x79C0` (scratch object `0x34A9F50`, not replayed: every reader writes it first). |
| Skipped searches | `0xF4AF5`, `0xF4ACF`, `0xF4A78` | `call 0xDAAC0` (`E8 C6 5F FE FF`), `call 0xDA590` (`E8 BC 5A FE FF`; with `+0x80 != 0` directly `E8 13 5B FE FF`, same failure writes). |
| Direct attempts | `0xF32B0`, `0xF3060` | Entries `48 89 5C 24 08 48 89 6C 24 10` and `48 89 5C 24 10 48 89 6C 24 18`; called natively (`manager, sx, sy, tx, ty`). Both step only over set direction bits of `0x51890D0` and write the unit's route buffer. |
| Search stamps and connections | `0xDA783` | `movsx r11d,byte [rdi+rdx+51890D0h]; cmp [rdx+rdi*2+52C254Eh],r8w` (the command runtime's cursor proof contract): stamps `0x52C2550` (`nativeProbeGrid + 0x9CA40`), direction bytes `0x51890D0`. |
| Neighbour offsets | `0x405EDB0` | Per-row direction offsets (as the command runtime's cursor proof). |

Path manager fields: start/target `+0x08..+0x14`, modes `+0x80`/`+0x84`/`+0x88`, generation `+0x04`, search flag
`+0x7C`, counters `+0xA8`/`+0xAC`, route length `+0x155F68`. Region gate inputs: `0x50EC690` through the command runtime's
`pathRegionGrid` (read as signed shorts, target region 0 returns 0 without `0xE2F60`). There is no
pattern fallback: the replay is bound to the audited instruction sequence, so any byte mismatch logs an error
and leaves the feature off (every member keeps Vanilla's builder). On a new DLL repeat the audit: F4930's ground
path and writes, F32B0 and DAAC0/DA590 edge rules, the readers of search stamps/distances/queue/continuation and
of `0x34A9F50`, and the gate routing filter (`GateNativeSearchScopes`, `IsDirectionAllowed`).

### Failed moat-mode builds (`src/MoatFailureProofs.cs`, installed by `FriendlyMoatTraversalProvider.InstallMoatFailureProofs`)

Feature owner: MoatMove (anchor core active). Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(audit 30.10.2026, `GROUND_ROUTE_BUILDERS.md` "0xF4930 moat mode and 0xDAFD0"). A moat-mode request whose start lies in
the stamped component of an earlier failed `0xDAFD0` search, with unchanged edge inputs on its border, replays `0xF4930`'s
moat-mode path natively up to `0xDAAC0` and skips `0xDAFD0`.

| Entry | Reference RVA | Validated bytes and use |
|---|---|---|
| Moat-mode entry | `0xF49D5` | `xor ebp,ebp; mov [rbx+7Ch],1; mov [rbx+155F68h],ebp; cmp [rbx+84h],ebp; jne` (23 bytes, replayed writes). |
| Failure writes, 79C0, budget | `0xF4A16` | 65 bytes: `lea rcx,[0x34A9F50]`, `inc [rbx+0ACh]`, `mov [rbx+7Ch],ebp`, `call 0x79C0` (called natively: `rectangle, sx, sy, tx, ty`), `mov eax,[0x34A9F5C]; add eax,4; mov [rbx+155F68h],ebp; imul eax,eax; cmp [rbx+80h],ebp; je`. |
| DAAC0 call | `0xF4AA0`, `0xF4AD6` | `cmp [rbx+88h],ebp; je` and 40 bytes ending in `call 0xDAAC0; test; jnz` (budget `eax+eax`, mode 0; called natively through the same address). |
| DAFD0 dispatch | `0xF4AFE` | 92 bytes: `+0x88`/`+0x84` checks and `call 0xDAFD0` with 400,000 and mode 0 (skipped for proven requests). |
| Failure return | `0xF4A7D` | `test eax,eax; jnz; xor eax,eax; jmp` (return 0). |
| DAFD0 validity, generation, budget, stamps | `0xDB004`, `0xDB070`, `0xDB164`, `0xDB519` | `0x3A11EA4[y*800+x]` test, `inc [r15+4]` with the 32,000 wrap, ring head compare with `param_6` and `cmp r13d,0x4E51F`, distance/stamp writes (`0x5225B10`, `0x52C2550`). |
| Edge inputs | `0xDB293`, `0xDB442`, `0x107160`, `0xC07C0` | `lea rcx,[0x32DE440]; call 0x107160`; `movsx edx,[0x4B6AA50]; lea rcx,[0x64CCBB0]; call 0xC07C0`; the predicate (47 bytes, `lea rdx,[rip+0x049C6EA6]` = `0x4ACE010`, stride `0x9C`, word `+0x6A`); `0xC07C0`'s type word (`+0x12E`, stride `0x32C`). |

Tables read for the border hash: `0x51890D0` (direction bytes), `0x48F71B0` (flags), `0x4DDD350` (heights), `0x4B6AA50`
(buildings) with `0x64CCCDE + b*0x32C` (type), `0x4ACE010` with `0x32DE440 + i*0x9C + 0x6A` (special-structure state);
`0x405EDB0` per-row neighbour offsets (also index `y*8 - 1`, as DAFD0's side test reads it), `0x402FF2C` row starts and
the Extender's column table. DAFD0's and DAAC0's direction loads (`0xDB242`, `0xDACB2`) are not pinned: APIShared's gate
filter hooks them. There is no pattern fallback; any byte mismatch logs an error and leaves the feature off. On a new
DLL repeat the audit: F4930's moat path and writes, DAFD0's exhaustiveness (ring size vs budget) and every edge input,
DAAC0's relation to DAFD0, and the readers of search stamps (see "Failed ground builds").

Plague clouds (`src/PlagueRouteRules.cs`, `src/PlagueDamageModel.cs`, option AvoidPlague, audit 02.11.2026, same hash). The
records come from the effect manager `FireRouteRules` binds; no RVA of their own. Hard-coded Vanilla facts to recheck on a new DLL:

- **Records:** type `+0x3E` = 22 (`ProjectileType.Disease`), state `+0x3C` 2 (damaging until 3, fade phases 1016..1023 included;
  creation in state 1 does not damage). Position `+0x4C/+0x4E` in 1/8 tiles; `0x9C730` takes the tile as position >> 3.
  Step every 31 ticks (`+0xAA`), direction `+0xB0` (0 N, 1 NE, 2 E, 3 SE, 4 S, 5 SW, 6 W, 7 NW), steps left `+0xB2` (a new
  direction from the simulation RNG at 0).
- **Area (`0x9C730`):** cloud tile, 8 neighbours, 16-tile ring (offsets at `0x2DB750`), all within Chebyshev distance 2. Vanilla
  gate for neighbours and ring: `|H(cloud) - H(tile)| < 120` with `H` = `0x6B910` (raw height `0x4DDD350`, or building roof
  `0xC07C0` on raw height, on DefaultHeight for main and inner gates). Roof table in `PlagueDamageModel.Roof`.
- **Per-unit gate (`0x192750`):** tile flags `0x10000100`, building types 40..47 and 74..78, unit-type table `0x32BC40` (among
  soldiers only the lord is immune; the also immune `CHIMP_TYPE_HEALER` is the apothecary's civilian, the controllable
  `CHIMP_TYPE_BEDOUIN_HEALER` is not immune), healer resistance only scales the damage.
- **APIShared policy:** lanes and standing planes as in `APIShared/src/Projectiles/PlagueHeightAssembly.cs` (`GenerateSurface`,
+
+  returns no policy (Vanilla rules).
  returns no policy (Vanilla rules). A unit's standing height is taken as its tile's plane (exact for standing units on ordinary
  tiles; drawbridges and the unit field `+0xA5A` differ).

# Aus BugfixesAndQoL

### 2026-10-02: read-only Assassin gate diagnosis

See the hash-bound baseline `knowledge/ENEMY_GATE_ASSASSINS.md`. Four pre-change runs had 403/402/207/624 NoRoute results; the first three observed open/open, open/closed and closed/closed configurations. Automatic closure in the open runs led to retargeting; no persistent stuck-unit conclusion follows from the counters.

An optional passive APIShared observer measures the existing D9C40 detour, weighted/cache-route edges and native cache contents; it never changes search results. Existing deferred aggregates retain exact counts and numeric sums with no event cap. Gate edge IDs come from mask construction, overlapping identities remain ambiguous. New Unit fields were checked against installed public SE members, and the complete control WORD is reported. Native singleton reads use +0x84/+0x88/+0x90 and ten positive/negative PCL pairs at +0x416D8C/+0x416DDC with stride 8. No new hooks or executable mutations; original route/search/cache algorithms remain unchanged. Native-only flood fields and cache-hit/fallback measurement gaps are explicitly labeled. Versions and README are unchanged.

Abnahme remains open until paired Assassin runs locate the first different reachability result. No additional Assassin movement correction is included in this diagnostic build.

## Optional Assassin gate route policy (2026-10-02)

The existing D9C40 owner also filters its own weighted routes when an APIShared gate snapshot provider is active. No new native RVA, hook span or query. A* admission, route-cache validation and pre-publication validation share one immutable player snapshot; route and suffix cache keys separate its identity. Control uses verified public GameUnit low/high fields at 0x92/0x93 for gate contexts. Negative-destination/continuation calls and inactive-policy operation retain existing paths; freshness/identity failures retain the one native result before writing a replacement field. Preserve legitimate unmasked wall-climb transitions. Test mainmods without Testmod on updates.


### 2026-10-03: independent bridge diagnosis and gatehouse boundary

All bridge edge masks (including the old center seam) have been removed from EnemyGatePathfindingTest. Gate identity/axis linkage is retained. EnemyBridgePathTest 0.1.0 is read-only and independently registered through APIShared; mainmod-owned hooks emit existing results only when an observer is registered. No new native hooks or active bridge policy. The 22:46 experimental mask and its 5,712 NoRoute result are historical, not the current gate policy. Native/SE identities remain confirmed. Pure-gate game acceptance remains pending; see Testmods/EnemyGatePathfindingTest/ACCEPTANCE.md and Testmods/EnemyBridgePathTest/HANDOFF.md. Work commands use existing nested MoveHere and synchronous before/after fields; no task-index or return value is interpreted as proof of work execution.


### 2026-10-07: shared Assassin path hooks

APIShared.AssassinPathAPI is the sole owner of builder D9C40 and endpoint guards
D9F0C, D9F1C, E19D8 and E19F9. BugfixesAndQoL registers its existing weighted
builder and calls the shared original exactly once; its reconstruction wrapper
publishes logical state only. The testmod registers the optional gate rule.
Reference SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Complete audit: _inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/ASSASSIN_DIRECT_GATEHOUSE_CLIMB.md.

NativeX64 Indirect-only builder span is 10 bytes; actual scheme, FF25 entry,
pointer slot and trampoline displacement are verified before publication.
X64InlineHook spans are 16/15/18/23 bytes. Patterns and full incoming-edge checks
are in AssassinPathNativeDefinition; unique executable signature fallback cannot
authorize relocated continuation/layout contracts. Unknown hashes fail closed.
The installed RedBird 1.5 implementation was checked and exercised directly.
Pure assembler guards save flags/RAX/R10/R11, replay remaining wall/surface tests
and accept nonzero IDs only for live gate roof endpoints (types 45/46, IsWall).
Weighted reconstruction preserves the prior optional broad guard relaxation.

Hash-bound grids: building ID WORD at 4B6AA50, tile flags DWORD at 48F71B0,
320800 tiles. One-based building IDs 1..3999 use stride 32C, alive WORD base
64CCCDC and type WORD base 64CCCDE. These bases include the native sentinel.
Re-audit layout, roof placement/rebuild, cursor, AI gate action, reconstruction,
physical climb and neighboring-wall contracts on every native update.
SE's 196870 detour and mainmod selection adapters retain their owners. Fixes
1.25.1 gate filtering EAD8C/departure EACC3 has no overlap; preserve its targeting.
Hooks remain rooted until process exit; activation writes aligned policy data
only. No executable repatching or published teardown is permitted.

Source-linked production tests: _inspect/AssassinGateClimb/tests. Runtime and
installed-member preflight: _inspect/AssassinGateClimb/verify.ps1. Real in-game
human/AI acceptance is pending; see Testmods/AssassinGatehouseClimbTest/ACCEPTANCE.md.

### Exact weighted single-unit route publication (2026-10-07)

Native reference hash: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
E1640 reconstructs from step distances, with a mutable best distance inside its direction loop.
For target-first nodes T(1,1,d4),R(2,1,d3),P(2,2,d2),S(1,2,d1), it can accept R at direction 2,
then S at direction 4 against the already reduced distance 3. This replaces the cheap
S->P->R->T entrance route with a costly S->T climb. Weighted parents and tick costs
are not represented by the published unit-step distances. This is a confirmed static
counterexample, not yet causal proof of the user's particular gameplay run.

APIShared's existing F4930 owner now opens a synchronous, thread-local single-unit
handoff. Bugfixes stages a copied exact low-nibble-first forward direction sequence;
F4930 still executes once, then its checked output buffer receives the prepared bytes
before the 196280 consumer latches length/cursor/state. Successful staging retains the
original D9C40 field/result until the outer builder publishes. Failure inside a unit
frame preserves native data. Flood/continuation calls never stage; standalone queries
retain the checked stamp/distance publication path. Nested builders shadow all outer
frames, including unqualified/manual-probe frames. Delegates live only in the synchronous
frame, whose Leave restores its predecessor in finally; native hook roots remain permanent.

Existing hash-bound data contracts (no additional hook, fixed RVA, AOB or executable write):
- Path manager at module+60AD660: source int32 +8/+C, destination int32 +10/+14;
  Assassin flag int32 +88, moat flag +84, later alternate-builder flag +94.
  Exact publication requires Assassin enabled and the other two flags zero.
- F4930/E1640/E4E90/196280 prove output pointer +155F60, direction-count int32 +155F68.
- Unit manager module+67E8400: buffer +B4FE78 + one-based unitId*1000, capacity
  1000 bytes/2000 directions. Buffer arithmetic derives the ID and checks it against
  UnitAccess, type, true life, Global-ID, control player and native movement start.
- Existing grid bases: connections 51890D0, direction masks 312620, row table 402FF2C,
  heights 4DDD350, surfaces 48F71B0, building IDs 4B6AA50. Physical DCE60 accepts
  source-forward OR destination-reverse before climbing. E1640 tests its own
  target-to-predecessor connection, so reconstruction capability is checked separately.

All addresses derive from the canonical installed-hash disassembly and the existing
shared command layout validator. Fixed layouts have no independent semantic fallback;
search scope is the supported installed module only. Unknown hashes retain the existing
fail-closed feature initialization. F4930 hook resolution/backend remain unchanged;
its existing section-bounded function signature fallback and displacement checks apply.
On native updates re-audit field layout, buffer ownership, nibble reversal, movement-start
selection, alternate builders and the terminal 196280 consumer before permitting publication.
No new Assembly-CSharp access. Fixes gate targeting and Script Extender selection ownership
remain unchanged; the existing soft dependency loads the mainmod after Fixes.

Regression sources compile the productive handoff, encoder, and actual shared builder/
publication methods. Tests cover the expensive reconstruction shortcut, exact buffer bytes,
length, ID reuse, changed policy/pointer, nested frames and native exceptions. Physical
walking/climbing and open owned/captured gate roof acceptance still require an in-game run.
README files and versions remain unchanged during that acceptance.


### Integrated formation command contract (2026-10-08)

FormationTest is absorbed into BugfixesAndQoL; checkbox/presets/host synchronization keep
their existing key. FormationRuntime in APIShared uses the existing E1D30/E0970/118E00
dispatchers rather than installing a second native detour. Native 196280 remains owned
by the Script Extender event. Formation targets run before UnitMovementContext Pre;
completion runs after its Post. The accepted protocol-5 command carries kind, density,
direction, width, role placement, unit count and deterministic identity/target hash.
Consumed left/right release state is never restored. Shift queue transport retains only
its own marker; no old density encoding or fallback remains.

FBCB9319 native closure: 879A0/86680, 8B7E0/8C5F0, 195E30, chore 10AE0,
196100/11B520, E1D30/E0970/118E00/119F90/196280, and cursor/overlay
8F3DA..90088, 1222A0/417A0/41D10/41D60/436DE/1A13C0. Preserve authoritative
object, Assassin, terrain, region and owner checks. NativeDetour Indirect contracts are
validated by NativeDetourContracts; marker context displaces 17 bytes to 436EF,
AfterCallback, with All GPRs and replayed TEST/JE. Installed RedBird is exercised by
the copied-buffer regression; no published hook is torn down.

The merged marker renderer is process-owned by UnitCommandPathAPI.MoveMarkers.
Drag preview authorization is memoized per native pass; role dots use the same
authorization. Overflow and queue rendering share the original overlay/draw callbacks.
Installed interop is checked by _inspect/FormationIntegration/Verify-Interop.ps1:
GameUnit 0x490, GameTribe 0x688, cursor view 0x480, including all consumed field
widths/offsets. UnitAccess.IsReallyAlive uses UInt16 r_IsKilledByProjectile at 0x29C.
Game APIs are checked without emission against the true Assembly-CSharp.dll.
Fixes 1.26.0 additions (111C00 and 6A5D0) do not overlap this closure.
Formation config migration reads FormationTest_Serp.cfg without modifying it; existing
main keys win, invalid/missing legacy values use Block/2/Off/true.
Re-audit the complete closure, editor release fields, tile grids and both installed
hook backends after native/Extender updates. Runtime versions remain unchanged during
testing. Multiplayer/gameplay acceptance still requires an actual game session.

## Rally-point terrain slowdown (1.0.180)

The independent default-enabled `EnableRallyTerrainSlowdownFix` captures
effective movement delay before the type handler and restores it at the
shared APIShared.Units.MovementCadence preparation stage. APIShared owns the entry and replays all three loads. Register once at LibraryLoaded even when initially disabled. The UnitCommands check uses only the original load snapshot. Full audit and hook contracts:
`../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/RALLY_TERRAIN_SLOWDOWN.md`.

APIShared owns the seven rally placement patch spans. Pathfinding registers a
request during LibraryLoaded and toggles demand through
`EnableAssemblyPointPlacementFix`. Re-audit placement separately from unit
recruitment and rally movement, then test with the placement setting on and off.

For a native update, re-audit the entire recruitment/rally/type-handler/
dispatcher/movement/arrival/terrain chain for all 26 supported types.
Validate hash-bound unit layout, dispatch pattern at RVA 0x18410C,
its 8-byte indirect call plus 6-byte current-ID load, continuation
0x18411A, incoming edges, and actual installed RedBird inline displacement
(14 bytes). Also recheck cadence 0x184203 (23 displaced bytes), terrain
hook 0x19B506, and preservation of elevation and all later terrain/state
calculations. Never infer a new fixed layout from a signature match.

The capture transaction is optional: validation failure disables only
the new terrain correction. Settings publish atomic data flags with an
epoch; published hooks and native tables persist until process exit.
Keep the terrain setting separate from recruit running, including host
sync, presets, reset and search. Run the actual production generators in
`RallyTerrainGeneratorTests` and repeat in-game swamp, ford, uphill,
downhill and level routes with both running settings and loaded saves.

Formation rows follow-up (2026-10-08): internal protocol 6 adds ushort Rows. Wheel adjusts gesture-local rows; drag only sets the eight-sector facing. Width is validated against maximum rank width. Integer local coordinates precede rotation; exact reachable slots are reserved before obstacle fallback. Existing native selectors, permanent input/renderer hooks and installed SHCDESE 2.14.0 contracts are unchanged. No new public API or game-assembly access.


### Command engine ownership (2026-10-09)

Current state (07.11.2026): the command engine (`src/UnitCommands`), the formations (`src/Formations`) and the
former MoatMove provider (`src/Engine`) are all part of Pathfinding. The record below describes the 2026-10-09 split.

The coherent command engine is owned by BugfixesAndQoL/src/UnitCommands;
formations remain BugfixesAndQoL/src/Formations. MoatMove provides its optional
search/traversal implementation through the internal BugfixesAndQoL assembly
contract. APIShared only owns the public managed route-search preference events.
This ownership move does not alter native addresses, algorithms, delegates,
registration order, settings, formats or process lifetime.

Reference native SHA256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
NativeDetourContracts.cs is the exact128-entry function-prefix catalog; feature
native-contract files in Runtime/Native/Cursor/Movement/Moat/Attack/Formation
retain their reference RVAs, patterns, derivations and ABI checks. Initialization
validates the reference bytes against the Extender-owned scan image and the
existing bounded resolver. Fixed record/scratch/path layouts remain hash-bound:
a code signature does not prove a new native layout. Existing feature groups
fail closed independently; published hooks stay rooted and installed. No new
fallback is introduced by the move. Reaudit all affected flows, displaced spans,
incoming edges, actual NativeX64 scheme and layouts on a native/backend update.

Native movement wrapper18E1E0 has four parameters;196280 is its distinct core.
Unit records are0x490 bytes; movement preview snapshots/restores the record and
must retain the distinction between preview and actual world notifications.
The cursor dispatcher8C5F0 has PE unwind range[8C5F0,90500) including19 embedded
switch tables; the old candidate database end90001 is incomplete. Do not use
linear decoding of that entire range as proof of executable instructions.

Detailed local review/evidence: _inspect/APISharedOwnership/COMMAND_OWNERSHIP_AUDIT.md,
cursor-dispatch-targets.log, fixes-dynamic-command-spans.json and preserved
before-command-ownership sources. They are workspace audit artifacts, not public
APIShared dependencies. Source equivalence across70 moved files is checked modulo
namespace/friend ownership and two imports. Game acceptance remains outstanding.


### Formation movement permission correction (2026-10-11)

Owning feature: Formations. Reference native SHA256:
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
The existing 195E30/196100/11B520/118E00/196280 chain and 18E1E0 path probe
retain their existing signatures, search scopes, resolution and fail-closed rules.
No new RVA, hook or layout dependency is introduced. Group-member permission is
owned by Vanilla, not inferred from a positive path query. 11B520 excludes stationary
Ballista (3D), Trebuchet (28), Mangonel (29) and restricted states; 118E00 has its
own member predicates. 196280 does not repeat those checks.

The formation post-order retry now requires a matched, unvetoed terminal Post
with observed return zero. Missing calls, abandoned/vetoed frames and positive
returns never receive direct MoveToTile retries. Recheck current global identity,
life and tribe and retain the original extra parameter. Reaudit these event and
permission boundaries after Native/Extender updates; do not substitute a type list.
Evidence and pending gameplay acceptance:
_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/FORMATION_MOVEMENT_PERMISSION.md.


### 2026-10-11: preserve native ground cursor permission

Native SHA-256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
The complete cursor CFG [8C5F0,90500), including its embedded dispatch tables,
shows a separate permission channel from route reachability. At 8F10F R15D
starts at one. Target veto 198C40 at 8F1E5 and selection predicate 1811A0 at
8F1F8 can clear both EBX (reachability) and R15D (permission). 1811A0 scans
selected living, non-killed units controlled by the active native player and
requires a type other than 28/29/3D. These are the native stationary engines;
no mod-maintained type list is introduced. 198C40 retains its target/structure
restrictions. From 8F206 to the call at 8F325 no instruction writes R15.
Function names remain candidate; these register/data-flow findings are static.

The 196870 call at 8F325 is the native Assassin/special-selection fallback,
not a fresh movement permission check. Promoting its zero result from a
positive 18E1E0 path witness previously re-enabled EBX via E2CA0 at 8F350,
bypassing the prior permission veto. This produced false accepted cursor
feedback; 195E30 stages Chore17 before its own feedback/type checks. The later
formation fallback fix protected execution but did not protect this UI path.

The existing six-site adapter passes its RVA and, only at 8F325, R15D and R14D.
On FBCB9319, 8F127 calls 18D460 with first ID 1 and 8F12C stores the result
in R14. The incoming branches to 8F325 retain it, including after the loop
back through 8F100 for the player keep door. The fifth Win64 argument carries
this ID (zero is a native result) for the matching native unit manager.
The replaced full scan ends by writing max(1, nextUnitId) to the current-unit
scratch at 0x9302C4. The callback preserves that write via the bound executing
unit pointer. The other sites and an unbound scratch retain their own lookup.
The callback clears pending cursor state and retains a zero result when that
native ground permission is zero. Nonzero original/Extender results remain
full-width and authoritative. The other five sites are attack queries and
never consume their unrelated R15. Existing reachable-member and moat route
corrections remain after the permission gate. No marker suppression, extra
order, second 196870 detour, permission probe, or public interface is added.

Producer bytes and the existing complete displaced spans are checked before
publication. Production emitter tests execute all six Win64 callback paths
with permission zero/one and zero/nonzero/full-width results. The complete
production cursor fixture exercises pending-state clearing, provider settings,
route repair and attack isolation. Rendering still reads final native feedback;
formations and Shift commands continue through the original group/member
checks. Visible Vanilla comparison and multiplayer acceptance remain pending.

#### TEMP_GATE_ROUTE_ACCEPTANCE: output-mode evidence (2026-10-11)

Owner: existing UnitCommandPathRuntime F4930 detour; no added hook. Reference DLL SHA256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2, RVA 0xF4930. At the existing entry/exit, read already audited manager modes +0x84/+0x88/+0x94 and output length +0x155F68; capture original arguments 2/3 as raw values. F4930 at 0xF4B9C tests +0x94 and argument 3 zero before DB650/DA590 and E1640 mode-1 reconstruction. Entry eligibility is not runtime proof that this branch executed. +0x94 remains excluded from exact staged Assassin publication. Use the existing hash/signature and displaced-span validation of the functional owner; no separate executable patch or address fallback. Unknown/unowned context is not read; diagnosis is inactive without an observer and cannot authorize publication. On future native updates re-audit the whole F4930 search/reconstruction flow rather than removing this guard.

#### Drawbridge nonlethal gatehouse damage (2026-10-13)

Owner: src/DrawbridgeDestructionFix/FixRuntime.cs, permanent X64InlineHook.
Reference native SHA256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Audit the complete direct damage function 0x7EB00..0x7F88A, all incoming
edges, bridge coupling/removal, area damage, demolition and deferred removal
before adapting this feature. Hook 0x7EE6B displaces exactly 15 bytes (4+6+5),
continues at 0x7EE7A, and skips early bridge removal at 0x7EF87 only when
argument 8 is 1, type is 45/46 and the newly stored signed Int16 HP is positive.
Native manager slot stride 0x32C, type +0x12E, health +0x168; public view +0x5C.
Original displaced instructions must execute fully when disabled. Preserve
RAX, flags and all other live state. The installed RedBird backend must again
assemble/decode the production emitter and confirm its 15-byte displacement.

Test-DrawbridgeDestructionFix.ps1 and tests/DrawbridgeDestructionFix.Tests
verify hash, original bytes, layout, full-function control flow and 150 native
execution cases. Live interior bytes must match the reference function;
Extender entry instrumentation is allowed only in the first audited 64 bytes.
Unknown hash, conflicting bytes or an unexpected span abort this feature only.
Installation candidates roll back before publication; published hooks and
subscriptions remain statically rooted and activation changes only data.

EnableDrawbridgeDestructionFix is SyncHostOnly, defaults true, resets true and
participates in the existing preset/host/client/trail rules. Effective state
is EnableMod && EnableDrawbridgeDestructionFix. Existing dependency minima
and main version remain unchanged during main-mod acceptance. APIShared is
unchanged: existing public damage/coupling/lifecycle services suffice and no
second user justifies a new public native service. Diagnose installation and
state transitions, one identity-checked protected hit, and at most one observer
error; the observer exits immediately after confirmation. Do not restore test
snapshots, map summaries, geometry caches or per-hit logging.

Independent testmod revision 2 editor acceptance: 2026-10-13 16:57..16:59,
668 paired calls, 665 protected native decisions, 64 detailed surviving-hit
bridge captures and 3 lethal removals (both stone gate sizes), no errors or
pending follow-ups. This confirms the testmod, not main-mod or multiplayer
acceptance. Main-mod testing must include two bridges and bridge states,
option/mod disabled, demolition, projectile/area damage and multiplayer.


### Infinite patrol isolation from the Shift queue (2026-10-17)

Reference SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The existing hash-bound Chore-17 hook also reads the signed patrol-mode staging
field at RVA `0x86C1338` (between Y `0x86C1334` and move type `0x86C133C`).
Producer `0x195E30` stores argument 5 there; Chore-17 handler `0x10AE0` packs
one byte and sign-extends it on unpack before `0x196100` / `0x11B520`.
The field is read only during outgoing Chore packing. No additional hook or
executable-memory mutation is introduced. No semantic relocation fallback is
available for these staging globals; the existing fixed-layout hash gate remains
mandatory. On a native update recheck the complete pack/unpack flow and field
width/order together with the existing queue marker contract.

`TribePatrolMode.PatrolInfinite` bypasses queue marking and capture. Chore 71
(`0x176C0` -> `0x11C3A0`) retains its original one-based tribe ID, coordinates,
waypoint index and signed mode. Only the affected tribe's old queue and dedup
state are discarded. `PatrolOnce` and ordinary Shift Moves retain queue handling.
Production-entrypoint regressions: `tests/Issue6.Tests`; actual in-game looping
and real host/client acceptance are separate from those boundary-double tests.



### Formation command speech (2026-10-17, Issue 6)

Reference native SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
FormationFeature retains the canonical native hash gate. FormationSpeechNative is a
mod-internal callable adapter, not a hook or a replacement movement command.

- 0x11A1B0: selected dominant voice type. ABI: int(nativeTribeManager, int tribe,
  int* optionalCount). RCX/RDX are unused in this binary; R8 is the optional output.
  Despite the decompiler's void declaration, EAX returns the chosen type (verified
  complete disassembly and 0x195EA7 call). It counts selected, alive, local units of
  types below 90; ties prefer the lower type. No parallel voice table is maintained.
- 0x18D460: native selected representative. ABI: int(nativeUnitManager, int firstId).
  Use manager RVA 0x67E8400 and first Game-ID 1. This scans by native type priority
  and uses current-unit scratch global 0x9302C4; capture saves/restores that Int32
  in finally. The representative's current LogicGrid tile must not have bit
  0x40000000. Engineer (Extender enum) with GameUnit+0x388 != 0 suppresses speech;
  this field is manager+0x658+gameId*0x490+0x388, matching global 0x67E8DE0.
- 0xE0E0: int(nativeSoundManager), manager RVA 0x88E72D0. Preserves native
  busy-channel policy, including its per-player exception. This is checked inside
  the native frame, after DLL_RunTick has copied current Unity channel states.
- 0x3BC0: void(dialogueManager, int voiceType, int response, int targetTile).
  Dialogue manager RVA 0x64C4490. Response 6 is used when both leader/anchor axis
  differences are <=72; response 10 otherwise. Response 6 receives GetTileId(anchor),
  response 10 receives zero. Capture leader position before dispatch; never derive
  the voice from a delayed multiplayer receiver. NoChange (native zero) excludes Archer,
  Crossbowman and Catapult; Trebuchet, Mangonel and Ballista are always excluded.
  Archer_debug remains allowed. Native 0x3BC0 owns selection, duplicate suppression
  and special-type branches; 0x3770/0x38A0 and 0xEDF0 remain untouched.

Each code target first compares its complete-instruction signature at its reference
RVA within an executable PE section. If the comparison fails, the resolver scans
only executable sections for a unique match. Duplicate or missing search matches
fail closed. Data layouts remain hash-bound. Resolution logs distinguish the
reference comparison from an executable pattern fallback and report the resolved RVA.
Only speech is disabled on resolution/capture/playback failure; formation and
marker availability are not changed. No hook is added to any of these targets.

Local release capture -> accepted dispatch -> consumed input -> pending speech.
The existing 0x41D10 draw-list reset detour invokes the internal feedback callback
after its original. Full flow: DLL_RunTick 0x86680 updates channels, render 0x41D60
ends at 0x41D10, then dialogue 0x41C0 and sound/export paths run. 0xEDF0 writes
channel flags/path and emits a sound-volume record; the managed EngineInterface
reads speechFileName from returned play-state data. Callback exceptions cannot
repeat the original reset or disable markers. Only a matching thread-local
EngineInterface.run scope, held engine lock and observed render entry can consume
pending feedback on the simulation thread. No-buffer runs retain only the latest
request for at most one monotonic second; stale
map/player/tribe-global identities and feature disable discard it. Consume before
checking busy channels or emitting, so suppression/errors never replay a response.
This feedback remains local and does not change synchronized movement success.

Offline verification: tests/FormationSpeech.Tests executes production engine and
speech methods with boundary doubles, and checks real installed enum/layout,
canonical binary signatures, complete instruction spans and ambiguous/fallback
resolution. Audible output, Mono execution and real Host/Client acceptance still
require an in-game test; no installation is performed by the Issue 6 build.

Engine synchronization is initialized independently of optional audio through the
validated private static object EngineInterface.threadLock. Release-side capture
acquires it before stateSync; UI preview uses only nonblocking acquisition.
Both the temporary 18D460 scratch write and its restore
are inside this lock. The render-end emitter also requires Monitor.IsEntered
on the same object. EngineInterface.run holds it around preDLLCallActions,
DLL_RunTick and play-state copying; no new native call races the simulation.
The offline test checks this field against the real Assembly-CSharp metadata,
not a publicized assembly, and exercises separate input/simulation threads,
unprotected/protected callbacks, nested scopes, bounded pending feedback and idle
scope allocations. Native move types are NoChange=0, DefaultInSync=1, Fast=-255.

2026-10-26 integration correction: internal protocol 9 transmits requested rows
(zero = automatic), full selection count/hash and command intent. Wire fields 11
and 13 are reserved nil values. Preview width/hash never authorize or reject a
command; authoritative admitted members determine geometry and the execution hash.
Both shared destination collections stop after 4001 examined tiles; shortages
reuse valid slots deterministically, empty ordinary plans preserve previous orders.


### 2026-10-25: per-cursor mandatory region rejection reuse

Owner: Improved manual unit commands. Native SHA-256 remains
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
The installed 18E1E0 instruction stream confirms the ordinary branch at
18E391..18E3C6: with manager modes +84/+88 zero, E2610 is mandatory for unequal
PCLs and zero immediately returns failure. Its five arguments are manager,
signed player, signed source PCL, signed destination PCL and signed connection
mode. 18E39A reads mode at native record +9B8 (GameUnit +35C); player +6EE is
GameUnit +92, coordinates +71C/+71E are GameUnit +C0/+C2. The structure bias
is 65C and unit IDs/stride stay one-based/490. 196840 reads the completed-moat
flag from the unit's current tile ID (+72C, GameUnit +D0); do not substitute
GetNativeMovementStart's next-tile coordinates for this wrapper's coordinates.

The optional optimization validates that complete ordinary branch and the real
GameUnit field offsets at startup. It requires the already-published E2610 hook;
failure disables only reuse, retaining full probes. No native entry, hook span,
public API or serializer is added. The existing effective E2610 return is learned
only after one matching zero call and a failed, fully restored native probe.
Same-PCL/arrived/moat/special/ambiguous cases retain their full checks. Proofs
live only inside the existing consecutive cursor batch (8 contexts, 128 keys),
never across ticks, targets or native building calls. All executed probes retain
the full buffers, copies and repair suppression. Reaudit the complete wrapper,
mode hook, E2610 filtering and context isolation on native/interop/hook updates;
there is no signature-only fallback for this branch/layout proof.


### Cursor closed-set negative witnesses (2026-10-25)

Owner: ordinary manual cursor probes only. Native reference SHA-256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
No new native hook or native query. The existing F4930 wrapper observes its result
before the unchanged complete probe restoration; E2610 observation remains authoritative
for mandatory region rejection, including unequal zero/sign-extended PCL values.

The constructor already requires that exact full native hash. The optional ground
contract additionally checks the original F4930 prefix and DA783 connection/stamp
load span, never live patched bytes. Its dependent data layout is hash-bound: manager
+4 generation; +8/+C actual start and +10/+14 actual target; +84 moat and +88 Assassin
modes. Stamps are the second 9CA40-byte half of the existing 139480-byte probe-grid
snapshot (RVA 52C2550). Connections are 51890D0, direction bits 312620, row-indexed
eight-int neighbor deltas 405EDB0; Y is the public SE MapColumnLookupTable, independently
used by GetTileVectorFromId. The profile is read live via the validated APIShared
replacement, not SE's incorrectly-strided permission table. Profile Large=0 and
Default=1 follow F32B0/F3060, DAAC0, DA590 and DB650; all ordinary search edges are
subsets of the same directed connections. Special moat/Assassin modes are excluded.

A stamp generation in 1..32000 only proposes a vertex set. The set is validated over
all 320800 slots: actual start present, target absent, every allowed outgoing edge
ends inside the set, with bounded neighbor/row accesses. This direct closure proof
does not trust return zero, queue exhaustion, stale generations, search budgets or
successful reconstruction as evidence. Direction is preserved, never symmetrized.
Gate filtering is allowed only with the exact immutable snapshot captured inside the
existing builder scope; reuse enters a fresh existing scope and checks provider,
snapshot identity and IsCurrent. Missing scope/provider support validates against
the unfiltered superset instead. No new public API or APIShared source change.

Native 18E1E0 checks target availability (3A11EA4, y*800+x) before arrival, then
target flags 30, then profile-zero-only flags 10000100. The pure cursor precheck
preserves that order; these immediates are native bitmask contracts, not unit IDs.
No real order, building-query batch boundary or executed probe snapshot is changed.
Eight eager contexts contain four 5013-ulong sets each; capture requires selection
size >=16 and at most four attempts in one existing contiguous cursor batch.

For a wall cursor, the Move witness can use this proof when 196280's movement
start (Current or Next2) matches Current in both coordinates and packed tile ID.
The same-PCL branch in ManualLadderProbe uses a single dry segment. A different
Next2 start, multi-region route, foreign unrestricted transform or special traversal
keeps the existing checks. This does not change order admission or permit a move.
Recheck SP-pathfinding-rat8-on/off with 28 Sappers. The lower half of both the
central and outer wall must still show the attack cursor and accept the attack.

No semantic fallback is claimed for these data layouts on an unknown hash. On byte,
field/table or policy failure, retain full probes; new optional acceleration alone
is disabled. For a native update re-audit both direct-line profiles, all F4930
fallbacks, edge filtering, stamp/neighbor/row tables and 18E1E0 early-return ordering.
Regression evidence: FriendlyMoatMovement ManualHarness production paths and closed-set
oracle, existing GateRouting/Assassin fixtures; real island timing requires replay.


### Dry mixed-group recovery (2026-10-25)

Historical implementation, superseded by pre-mutation admission below.
Owner: failed human dry-ground Move/queue/patrol commands. Reference native SHA-256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
No new hook/site/span. The existing E2610 observer supplies an effective rejection;
tribe Post completes one existing 118E00 fallback only after zero return and zero
prior unit movement attempts, before frame clearing and queue/formation completion.
Original patrol/new-order inputs and native member permissions remain authoritative.

The E2610 query-only closure is manager+98/+C0/+C4 (three int32), bound to the full
native hash and complete 1589-byte body SHA-256
7F875ED003B5E0A047F394632F0F2F952D4364DCC9DD8C9A62D179441B39A0ED.
Original-image writer anchors E2660/E2747/E2C29 validate the displacements and
RIP-derived fallback at manager RVA 60AD660 +98 = RVA 60AD6F8. Independent writes:
E297E/E2996 for +C0; E298A/E29A5 for +98. The whole-function audit establishes the
exclusive write set; +C4 is E2660's counter increment. Query-only changes are
restored in finally; real simulation queries keep their state. No tile/unit buffer
snapshot is needed. GameUnit.r_PathConnectionMode at +35C uses signed-short native
semantics. Target availability uses existing 3A11EA4 y*800+x; PCL/flags use existing
packed tile views. No extra terrain traversal or placement search is authorized.

Unknown hash, writer/field mismatch or ambiguous/mutated command context disables
only this optional recovery; there is no signature-only fallback for the closure.
Re-audit 11B520 rejection/exit branches, 117C70, the whole E2610 and all writes,
118E00 member/waypoint checks, 196280 permission/path flow and Extender Pre/Post
input/result ordering on update. Baseline knowledge/MANUAL_GROUP_REGION_RECOVERY.md
and production FriendlyMoatMovement recovery/cost tests hold the evidence; game
latency and host/client acceptance are distinct from fingerprint/fixture results.


### Building cursor region rejection

The existing B70C0/E2CA0 cursor binding may reject a dry, ordinary cross-region
pair before taking the large 18E1E0 scratch snapshot. 18E1E0's mode flags are
cleared by the native-probe wrapper, 196840 tests the completed-moat flag on the
unit's packed current tile, and a zero from E2610 immediately fails the ordinary
cross-region arm. The shortcut validates the packed source and target against
the exact coordinates the original probe uses. Special starts and active
movement, work and ladder scopes keep their isolated native probe.

The E2610 trampoline retains the installed interior gate filter. The existing
hash-bound E2610 query wrapper restores +98/+C0/+C4. Rejections are shared only
within the synchronous B70C0 cursor decision, with the live tick, map epoch and
placement revision. There is no new hook and no persistent exact-route cache.

### Mixed-group admission before native order writes (2026-10-26)

Owner: improved manual dry ground commands and their executed queue/patrol steps.
Reference SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
This replaces the Post-only repair; it is not an additional retry/fallback layer.

New inline span 118F50..118F5E (14 bytes, 9-byte target store + 5-byte MOV):
664689BC2934090000BA65000000. Normal resume 118F5E, excluded-member target 118FBE.
The complete 118E00 body SHA-256 is FE838B2718364376F36321E32940F4418AF6678151501D17A74E0F4B0E897A39.
No incoming edge into the span or internal jump table was found. Existing common
entry 118E00 and Fixes' ordinary formation site 11BB38 do not overlap. Validate
immutable instructions plus unmodified live own span, actual backend displacement,
member predicates, EAX/RCX/R13/RSI identities and all continuation registers/flags.
The native stub performs no managed transition; its Windows x64 GS:30 token and
generation/global identity bind the reusable table to one executing command.
Only its reject exit sets a receipt byte in that command's table entry. The
queue reads the stamped receipt at Move Post, even if a nested move invalidated
the placement search after this member was skipped. The native slot is still
cleared on invalidation, so later members receive no receipt from a stale plan.

The enclosing runtime is full-hash bound. There is no signature-only update
fallback for this semantic closure. An unknown DLL inherits the enclosing runtime's
compatibility gate; within a compatible runtime, span/field mismatch or overlap
disables only admission. Permanent hooks remain installed and logically dormant.
The existing 117BC0 and E7C40 hooks choose the native common branch before its
unnecessary flood, only for the matching supported mixed command.

Additional audited data: GameUnit base65C, GlobalId +94 (native6F0), native mobility
field +442 (nativeA9E), query mode +35C. Independent mobility writer 19A44C reads
3226B0[type*4]. Player wrapper 196100 writes tribe+56C before the group event;
fully rejected invocations restore only that earlier flag through a nested frame.
Owner: the 196100 detour (reference RVA 0x196100, entry bytes
`48 83 EC 48 48 63 C2 4C 8D 1D 12 06 B3 07`, NativeX64 Indirect) is published in the
same transaction as the 118F50 admission gate, so the restore works without a
traversal provider. Its only caller is Chore-17 consumer 10AE0; without a provider it
calls the original exactly once. A provider registered later (MoatMove) only becomes
its logical target; if admission failed, `InstallTraversalCommandHooks` installs the
detour itself as before. Neither the Extender, Fixes nor APIShared hooks 196100
(checked 2026-11-03; the Extender hooks 11B520).
Argument contract: 10AE0 passes the unit manager 67E8400 in rcx (lea at 10C7C, call at
10CAB); 196100 ignores it and writes tribe manager 7CC6720 + tribe*688 + 56C. The
restore therefore addresses the runtime's validated tribe manager, never the first
argument (the earlier `manager == tribe manager` guard never matched Vanilla input).
118E00 clears native748/74C (GameUnit EC/EE/F0), NOT path flags F2/native74E.
196305/19630F read flags F2 and substep F4/native750: current only at flags0 AND
substep8, otherwise next2. Reuse GetNativeMovementStart; preserve unknown native
position-normalization cases (19B1B0) instead of simulating its writes.
Existing E2610 closure98/C0/C4 restores in finally; same-region equality is free.

Re-audit the entire input/Chore/player/group/common/unit/path chain, special-route
exceptions, queue insertion/execution distinction, zero-Post skips, formation
protocol7/full-selection identity and topology invalidation on update. See native
knowledge/MANUAL_GROUP_ADMISSION.md and the production/native execution fixtures.
Real game/editor latency and host/client results remain independent acceptance.

#### Fighting members on the forced 118E00 dispatch (2026-12-13, GRP-05)

Owner: `ManualRegionAdmissionBatch.PrepareCombatMembersForCommonMove`, called from the
118E00 detour (`ObserveCommonGroupMove`) only when the mod forces the member dispatch.
Reference SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
No new hook or patch: two read-only byte contracts in `InstallManualGroupAdmission`
(unmodified load image) and raw unit-manager reads/writes, like the 118F50 gate.
- 118E00 member predicates, RVA 0x118EE9..0x118F50 (seven compares and their jumps to
  0x118FBE): +0x6E4 == 2, +0x8F8 == 0, +0x8F6 == 0 (word), byte +0xA6B == 0,
  +0x918 != 0x6A (0x118F28, the melee skip), +0xA9E != 0, +0x6EC != 1. The offline test
  decodes 0x118EDD..0x118F50 and requires exactly these seven exits before the gate.
- 11B520 melee writes, RVA 0x11BF63..0x11BF99: `cmp si,0x6A` / `movzx +0x9A4; neg ax;
  shl ax,2; mov +0x92A,ax` / `mov +0x918,0x65`. Our write reproduces these bytes for
  admitted members in 0x6A that pass every other predicate; 118E00 then writes its own
  order unchanged. Also read: global +0x6F0, tribe +0x930 (GameUnit 2D4).
Meaning (static audit): +0x92A is a signed engage pause counted up to 0 in 182B00 and
required to be 0 by the contact step 195170; 195170/193B80 save the state in +0x91E;
1853F0 -> 1976C0 restores it and replans to +0x744/+0x746 after the fight.
On a byte mismatch the whole manual admission stays off (fail-closed, same owner as
the gate); no pattern fallback, the field meanings are bound to this hash.



### 2026-10-26: separated-group cursor, gesture proof and ordinary destination slots

Owner: Improved Manual Commands / Formation Enhancements. Reference native SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.

APIShared VisibleMapRenderEvents now owns the permanent demand-gated entry at
`41D60`; BFQ registers its preparation callback there. The former BFQ context hook
is removed. The shared Indirect/10 publication displaces the first two 5-byte saves
(`48895C2410 48896C2418`) and resumes at `41D6A`; see the shared contract below.
The complete renderer range is `41D60..4580E` (exclusive end), body SHA-256
`3EF71AC141815F4AAD74E1A20B6991425175728DA09EC4F07E2C813DF8533FFF`.
`DLL_RunTick` calls cursor selection at `86920 -> 8C5F0`, then renderer at
`86A68 -> 41D60`. Cursor kind is cleared at `45702` before `4570C -> 41D10`;
the existing end-of-render speech callback cannot authorize a gesture.

The entry has six Win64 integer/pointer parameters, with no incoming flags or
XMM parameter contract. The production guard bypasses Mono when no gesture is
pending. The full executable-section direct-branch superset scan and exception
function entries contain no interior entry into `[41D60,41D6F)`. The sole direct
caller is `86A68`; audited switch data does not target the prologue. Inspect the
whole function and its indirect/switch targets again on any native update.

Resolution intentionally remains hash-bound: the common save prologue alone is
not a safe unique semantic fallback for the cursor-producer/render/clear timing
contract or the existing cursor field layout. Validate pristine entry bytes and
exact live span before enabling; an overlap/layout failure disables local formation
input while the independent admitted-group/default-slot path remains available.
The observer and its demand byte remain rooted until process exit; resets only
clear logical demand. No extra per-unit or per-visible-tile callback is added.

Own-unit repair is bound to ground call-site `8F325`, ordinary mode 1, the native
nonzero R15D permission, stable own living-unit identity and an ordinary positive
same-PCL witness. Stationary native types from `1811A0` (Trebuchet, Mangonel,
Ballista) and Assassins do not provide the shortcut. Digger capability alone does
not block an ordinary same-PCL witness; actual moat/structure starts retain their
special checks. Current
packed tile and native next movement start must both be ordinary and in the target
PCL. Attacks and special paths keep their existing exact providers. No new full
cursor path-probe loop is entered for friendly hovers.

`118E00` has no selector; ordinary mixed groups without a prepared formation collect
one bounded set of default slots, using the audited `11BB33..11BB45 -> E1D30`
spacing 1. Capture is shared with Vanilla formations, at most 4001 inspected nodes,
with reused visited/queue buffers and finally cleanup. True slot shortage repeats
existing cells deterministically; no valid slot rejects before queue/member writes.
Destinations are consumed through the existing UnitMoveHere Pre event after the
unchanged native `118F50` admission gate. No extra full path probes or move calls.

Preview admission captures once per gesture under the existing validated private
engine lock (nonblocking from UI, otherwise deferred into the native run). It never
activates a native mask or constrains later authoritative admission. Internal formation
protocol is 8; packet shape, public APIs, SDK and mod version are unchanged.

Evidence: `.work/a/island-targets/001/native-audit.json`, production friendly/moat,
formation, Shift, Assassin and gate regression suites; `GroundFrameMachineTests`
executes actual entry bytes/production demand guard with six arguments and stack
checks. Game latency, actual island replay and matching-build host/client acceptance
remain separate from these offline proofs.


### Formation anchored cancellation and survivors (2026-10-26)

Reference native SHA-256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
No native hook or public API is added. Protocol 10 preserves the 16-field wire
layout and permits one surviving member of a gesture begun with multiple units.
The full selection count/hash requirement at execution applied to protocol 10.

### Frozen formation orders (protocol 16)

Keep the authenticated formation channel and explicit 22-field formatter in sync
on all peers. Freeze the sorted roster, unit global IDs, exclusions and assigned
tiles before release. Block index zero carries the whole order when compressible.
Otherwise send one-based blocks of up to 120 raw rows, retaining the same operation,
tribe identity and full roster hash. Recheck the Extender limit (currently 1200 bytes
including the packet ID) and native Chore scheduling when updating either dependency.

Every block must pass native sender and current tribe authorization. Only a complete
order may invoke movement. Validate ordering and the full roster hash after joining,
then match surviving identities to their original destinations. Orders without a
slot plan still require the unchanged selection. Never replay a partial send.
A newer operation from that sender supersedes an unfinished order. The receiver
clears staged state on transient reset and does not persist it to saves.

Regression coverage includes Formations.Tests, FormationAuthorityTests and the
paired MP-large-formation and MP-split-formation scenarios. Verify one application
per sender, identical destinations after losses on each peer and subsequent reload.
The largest two-peer in-game case verified here used six Chores per player in one
tick. Offline assembly of 84 blocks does not establish native transport capacity.

Ground rejection ownership requires coherent fresh anchor feedback, mode1,
kind5, fileAC, image41, command17/detail-10 and no hovered unit/building/wall.
These are the terminal 8F3DA..8F45E ordinary-ground result and cursor kind5;
other reject sprites, mode5 attacks and interaction details1/3 do not qualify.
An owned two-tile drag consumes its rejected release without staging any move
or voice. A confirmed Move keeps its press anchor. Vanilla/unclassified clicks
retain the native path. Once claimed, dispatch/UI errors cannot restore the edge.

Wall move priority (12.12.2026, BEF-07/GRP-01, `src/UnitCommands/Integration/WallMovePriority.cs`): inline hook
at 0x8E8A8, 15 bytes `4A0FBF8426E6060000 6683F83B 7710` (MOVSX RAX,[RSI+R12+6E6]; CMP AX,3B; JA 8E8C7),
resume 0x8E8B7 (mask `49B8000000108001000C 490FA3C0 7230` validated), accepted continuation 0x8EF78
(`488D3D31FEFC03 EB0E`, the continuation of Vanilla's successful mode-0 query at 0x8E8F1). Only incoming
edge 0x8E843 plus the fall-through from 0x8E8A0 (byte-wise rel8/rel32 scan, 12.12.2026). Live registers: CL
overTopHalf (0x2D4D78), DL Ctrl ([RSP+0xE8]), R14 representative of 0x18D460, RSI = R14*0x490, R12 unit
manager; the stub saves all volatile registers, XMM0-5 and flags like 0x8E207 (same aligned frame of
0x8C5F0). Ladder-capable units are asked live through APIShared `UnitPathTraits.CanUnitUseConnection` (table 0x32BDB0, reader 0x181E00).
The witness is FortificationMovePriority's (building 0, member rule DirectTile) restricted to members that
pass Vanilla's single-unit gate; it is consumed at 0x8F325 like the roof priority. Requires the roof priority
to be installed; otherwise Error PATHFINDING_WALL_MOVE_PRIORITY_UNAVAILABLE and Vanilla. A changed image must
re-audit the gate order 0x8E82E..0x8E8F1, the mask, the table and the register contract; hash-bound, no
pattern fallback (register liveness cannot be proven by a signature).

Ladderman wall move (25.12.2026, same file): inline hook at 0x8E734, 14 bytes `486305FD369803 488D3D6E06FD03`
(MOVSXD RAX,[3A11E38]; LEA RDI,[405EDB0]), preceded by `85C0 744A` (validated), resume 0x8E742, accepted continuation
0x8EF78. Vanilla's placing branch for any selected ladderman (0x18DBB0 at 0x8E72B); only edge is the fall-through from
0x8E732 (byte-wise rel8/rel32 scan). Same frame and live registers as 0x8E8A8, but CL/DL are not loaded yet: the stub
reads overTopHalf at 0x2D4D78 and Ctrl at [RSP+0xE8] itself. Both displaced instructions are RIP-relative and re-emitted
with their absolute targets. Failure: Error PATHFINDING_LADDERMAN_WALL_MOVE_UNAVAILABLE and Vanilla's placing.

Formation climb confirmation (12.12.2026, G18/FOR-01, `FormationClimbMoveAllowed`): the accepted
ground/structure branch (edges 0x8F360/0x8F367) reaches 0x8F419; with wall hover 0x3A11E34 == 1 it
writes detail -1, image B5, file AC, command 1 and R13D 4, and the kind table 0x90088[R13D+1]
sends 4 to 0x90054 (kind 5). 0x8F432 is the only image-B5 writer in .text; all other R13D=4 sites
(0x8CEBB, 0x8DC7B, 0x8E7FB, 0x8F3E4, 0x8D8AE) write image 41. A changed image must re-audit the
kind table, the single B5 writer and that this cursor still releases an ordinary Move.

Survivor refresh runs under EngineInterface.threadLock then stateSync, using the
existing LocalSelectionAPI completed snapshot and UnitAccess.IsReallyAlive.
The native WORD death marker at GameUnit+29C covers melee as well as projectiles;
AliveState alone does not prove life during death animation. Per-gesture identity
maps and marks are reused; the unchanged refresh allocates no buffers. Dead entries
may remain in the completed selection; filter them from current live metadata.
Reused selected IDs, live deselections, ownership/type changes and new IDs never
inherit the original proof. Proven survivors retain shape/facing/row intent.
Removed original slots or a death-related group change use Vanilla placement at
the same anchor, density1, no role placement. Empty survivors consume without move.

Cursor count may lag confirmed deaths until the next native export; only an
engine-validated survivor rebind permits counts between surviving and original
count, and the current/original group. Cursor output never authorizes a new ID.
UI preview removes dead members without repeating regional classification.

Unavailable selection defers only an already-owned release: run the original once
with neutral input, restore its exact snapshot only if the same gesture still
owns it, then retry after simulation progress. Abort clears that old command edge
without clearing a new down/opposite button. A native-only deferred release also
freezes held controls. Released/deferred previews cannot republish markers.
The original input contract is documented in MOVE_COMMAND_RELEASE.md. Two-thread
speech, actual gesture/packet/formatter/dispatcher/slot/unit-state fixtures and
native mask/entry machines remain separate from actual editor/host-client acceptance.


### Native weighted Assassin search (2026-10-30, `native/AssassinSearch.cpp`, `src/Assassins/AssassinNativeSearch.cs`)

`BfqolAssassinSearch.dll` (contract `0x01000002`) runs the bucket variant of `TryBuildWeightedRoute` with identical
results. It adds no RVA of its own: it reads exactly the tables the managed search binds in `InitializeNative`
(valid coordinates, row lookup, tile flags, building, height, occupancy and direction masks) and calls the special
tile predicate `0x107160` with context `0x32DE440` through the same addresses. Gate policy masks come from the
published `RouteTilePolicySnapshot` bytes; masked edges, other policy shapes and direct gatehouse endpoints call back
into the managed predicates. On a new DLL nothing changes here beyond the managed search's own RVA checks; the
offline comparison (`tests/AssassinPathfinding.Tests`, `VerifyNative`) must stay identical on every fixture terrain.
Without the DLL, or on a contract mismatch, a warning is logged and the managed search runs.
`VerifyNative` also compares the production policy shape (byte mask read by the kernel, tiles beyond
the mask allowed, masked climb callbacks answering true at a live gate) and a throwing managed callback: callbacks never
let an exception unwind through the kernel; a failed callback discards the native call, the managed search repeats it
and fails at the same predicate, and the following searches still agree. `GateRouting.Tests` checks that
`DirectionMask` and `IsDirectionAllowed` of every captured gate snapshot decide identically.

#### Stockpile wall eligibility (2026-11-13, contract `0x01000003`)

`PathfindingAssassin.dll` and `AssassinNativeSearch.Tables` append a UInt32
`NonClimbWallFlags` (offset 96, x64 table size 104). The managed binding supplies
`TilePropertyFlag.GoodsyardRelated`; the C++ kernel contains no separate stockpile
ID or flag value. Both managed and native climb fallback require at least one
endpoint with `IsWall` and without the excluded flag. Ordinary forward/reverse
connections remain authoritative before this test. A*, existence, backward proof,
group fields and cached-route publication use this same eligibility.

Reference native SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
No new native address or hook is introduced. APIShared's existing E19F9 endpoint
owner enforces the same rule through the opt-in three-argument
`SetWeightedReconstructionEnabled(..., ignoreGoodsyardWallFlag: true)` contract;
its two-argument API retains previous behavior. Keep types are not blacklisted.

The user's `test_assassinkeep.map` (SHA-256
`928340F97CB9768DF65C7FE60C111A7322E70C6DA14731744D05AA862F20A034`)
contains stockpile(368,398): flags 0x102, height18, connections0x04, building0,
beside Keep(367,398): flags0x10008000, height8, connections0xF1, building1.
Neither ordinary east/west bit connects them. The old fallback admitted this edge;
DCE60 initialized descent128 with height10, then 16CD70/180A80 committed the Keep
tile and 184FD0 added its separate roof height. The regression fixture executes
the productive managed/native search, group field, reachability and cache checks
on both directions of this edge, with real-wall and ordinary-connection controls.
On a native/SDK update, re-audit the flag semantics and the existing search,
reconstruction and physical transition chain; a matching C ABI alone is insufficient.

#### Replacement Move during a climb (2026-12-13)

The existing synchronized player wrapper and Extender group publisher stage an ordinary Move. The accepted-target boundary clears pending replacements on Stop. The native `11B520` and `118E00` movement loops skip active climbers, which leaves their packed route and transition state intact. No additional native span is patched.

For a ladder, `1988F0` writes the exit coordinates into Next2 X/Y without updating the packed Next2 tile ID. Match those coordinates to the reserved exit, then check the packed Current ID after `187110` has committed the landing. The existing `19AB10` completion then calls `196280` at `19B156`. Before redirecting its UnitMoveHere event, match the old destination, landing height, cleared climb flag and still-present record ID and serial. The slotless executor sees the replacement as the same landing replan. If an ordinary ground cursor rejects a selected climber's current approach, the existing `8F325` witness checks the verified landing against the requested tile. Native selection and target vetoes still apply. The synchronized click separately checks the actor's reservation.

For an Assassin, `16CD70` completes the climb around `180A80` and returns to ordinary movement. During a descent the lower tile is committed before the animation ends. By the first ordinary tick the next walk step can already have started. Check the original landing coordinates and height, then use the same validated start tile as `196280`. The deferred Assassin Move enables the same scoped path-manager climb mode at +0x88 as the normal admitted group Move. Both paths qualify the new destination at capture and before publication. Save/load carries the actor identity and existing order alongside the replacement. The existing cancellation was audited with the native Stop dispatcher and is used only through that dispatcher.

#### Managed command acceptance and Assassin scope lifetime (2026-11-14)

`TribeCommandDispatchBoundary` permanently wraps the two public static Script
Extender publishers `BulkTribeDetours.c_game_tribe_issueorder_movehere_hook_impl`
and `c_game_tribe_issueorder_withtarget_hook_impl`. These are managed boundaries;
no overlapping native detour or new native RVA is installed. Each wrapper calls
its original exactly once and restores the captured thread-local Assassin parent
in `finally`, including vetoes (which emit no Post) and exceptions. A mission epoch
change prevents restoration of an old mission parent. Normal Pre/Post scopes still
capture and complete their existing diagnostics. Current-cache readers inspect
the original mutable Pre arguments: a current veto yields no command cache and
does not prune a temporarily vetoed parent or borrow an outer cache.

A `SafeIlHook` on the target publisher inserts the final accepted-action callback
immediately after the Pre `Raise`, before the unchanged Skip branch. Validate the
actual typed constructor's Pre constant and five original argument pushes, its
single local assignment, the two typed Raise calls, and the branch over Original
and Post. MonoMod exposes branch destinations as `ILLabel` during manipulation.
Queue reconciliation, Assassin Stop cancellation and Engine target replacement
run in that order only when all mutable R3 observers have returned with Skip=false.
A later observer can therefore restore execution after an earlier veto; this must
still perform the accepted actions, preserving the player's synchronous Chore depth.
The callback does not modify arguments, Skip, ReturnValue, native call count or R3
publication. APIShared's `AiMilitaryOrderBroker.TransformTarget` may replace the
Original delegate invocation; validate composition in either IL-transform order.
Combat resumption has no dependency on this command boundary and retains its
independent validated-layout installation.

The queue subscriber leaves an earlier veto's cohorts and observed attack intact,
while still stripping private MP marker bit 0x80. Weak metadata on those exact Pre
arguments allows the final accepted callback to retire the preceding queue and
record the immediate order if a later observer restores execution. It never
resamples Shift, re-enqueues, replays, or emits an event; AI, selection, SP settings
and MP readiness admission gates remain in force. Map resets discard the metadata.

Publish all three managed hooks before activating their dependent consumers.
A failed later SafeIlHook rebuild permanently latches the boundary unavailable;
the rebuild handler performs no game/native/UI writes. Assassin builders preserve
their one Vanilla result, and the Engine/queue clear their owned automatic work on
the next simulation callback. Published hooks remain installed and dormant.
Offline regression checks compile actual installed SE IL with the API broker,
execute production Pre/Post scope and queue methods, and compare Stop unit bytes.
The standalone command-boundary runner also probes a held-before-hook native thunk
when executed by the installed game Mono; CLR cannot marshal `NativePointer<T>`.
These isolated checks do not replace an in-game host/client acceptance test.

#### Group fields of Assassin group moves (2026-11-03, initially contract `0x01000002`)

`bfq_assassin_field_create`/`bfq_assassin_field_route` answer the members of one Assassin move command with one
backward Dijkstra from the move target over exactly `Search::Run`'s edges and costs (`Search::Edge`): each member
follows the exact descent along it until the box around target and slot (margin 8), then `Run`'s A* to its own slot.
Near-optimal like MoatMove's anchor routes (user decision 2026-11-03), never cheaper than the per-unit optimum
(`VerifyNative`); the per-unit `Run` is unchanged. Reference SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Managed contract (`TryStageGroupRoute`,
`UnitCommandPathRuntime.TryPublishAssassinGroupRoute`):
- Fields are built only inside a move command scope (`TribeIssueOrderMoveHere`, target tile = anchor), for the path manager singleton
  `0x60AD660` with `+0x88 != 0`, `+0x84 == 0` and `+0x80 == 0` (F4930's Assassin branch, audit `ASSASSIN_RECONSTRUCTION_REPAIR.md`),
  request start/target from `+0x08..+0x14`, and a qualified single-unit frame (`AssassinPathAPI.TryGetCurrentWeightedRequest`).
- The staged route is published through the frame without calling F4930 (no `0xD9C40`, `0xE1640`, second `+0x94`
  pass), the precedent of MoatMove's single routes. The frame's `+0x94` identity test is skipped while Vanilla's
  builder did not run, because `+0x94` then holds the value of an earlier reconstruction (`E1110`/`E1640` are its only writers).
- `Complete` follows `Stage` directly, with no game code in between: the group route's validator validates in full at
  `Stage` and answers `Complete`'s repeat once with that result (`CachedRoute.GetGroupRouteValidator`; the unit identity is
  still rechecked). Any other outcome, including an exception after staging, replaces the frame, so no group route
  reaches the builder path.
- Every other request, a rejected or unpublished route, keeps the unchanged per-unit path (Vanilla builder + weighted search).
- Recent fields (as many as the native pool keeps) are reused for 400 map ticks by later move commands to the same
  target with the same profile key, and by single requests outside a command scope whose target is a slot such a field
  answered (post-combat resumption, `AssassinCombatResumeRuntime`). A single request never builds a field.
On a new DLL: re-audit F4930's Assassin branch, the writers of `+0x94` and the frame publication fields before enabling it.


### One-pass flood member check (2026-10-30, `src/UnitCommands/Native/TribeFloodMembership.cs`)

Feature owner: the command runtime's tribe flood hook (`AllowTribeFloodFillForMoveOrder`). Reference SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Instead of calling Vanilla's `0x124740`, the hook
computes its result in one pass (audit: `MANUAL_GROUP_ADMISSION.md` "Admission flood and member check 0x124740").

| Entry | Reference RVA | Binding |
|---|---|---|
| Member check | `0x124740` | Resolved RVA must equal the reference; body `0xAC` bytes, SHA-256 `FFB294BD...C9817C`. |
| Group member lookup | `0x119F90` | Resolved RVA must equal the reference; body `0x8C` bytes, SHA-256 `CD5DAE0B...BD1544F`. |
| Data | tribe stride `0x688` (`+0x40`, `+0x5C`, bitset `+0x60`, 625 words); unit stride `0x490` from `0x67E8400` (`+0x6E4`, `+0x8F8`, `+0x72C`); stamps `0x52C2550` | Read exactly as the two bodies read them. |

No pattern fallback: the replica is bound to the two audited bodies. A different RVA or body leaves
`exactFloodMembership` false and the hook calls Vanilla's original as before. On a new DLL repeat the audit of both
bodies and of `0x11B520`'s retry loop, update the hashes, and run the replica test in the engine harness
(`tests/Engine`, `FloodMembershipExactTests`) plus a DEVDIAG run (`uc.flood.exactMismatch` must stay absent).

### Current group flood slot bound (2026-12-13, `src/UnitCommands/Native/LadderFloodSlotBound.cs`)

Feature owner: the group-move selector (`SlotlessLadderGroupMove.cs`, `BoundCurrentGroupFloodSlot`, called
from the existing E1D30 detour after the original selector). Reference SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. For an active Pathfinding move with a
matching `0x11B520` frame and the current flood seed at the order target, a selector result at or beyond
the flood tail becomes `0xE1D30`'s own end-of-list output (audit: `MANUAL_GROUP_ADMISSION.md` "Slot selector
0xE1D30 and the post-flood writers 0x119EE0/0x119E30"). The member-dispatch replica uses the same ordinary
`DA590` neighbor order, one selector cursor for all spacings, and the 3,999-entry assignable queue prefix.

| Entry | Reference RVA | Binding |
|---|---|---|
| Slot selector | `0xE1D30` | Body `0x13F` bytes, SHA-256 `A68568DF...4596A2`; end-of-list output `0xE1E30..0xE1E5F` (index 0). |
| Ground flood | `0xDA590` | Body `0x4BC` bytes (to `0xDAA4C`), SHA-256 `1F1DFB43...8F043E`: stamps before enqueueing, tail `+0x155F44`. |
| Moat flood | `0xDAFD0` | Body `0x678` bytes (to `0xDB648`), SHA-256 `0944E419...658F3E`: same queue, tail wraps only after all tiles. |
| Group move | `0x11B520` | Body `0xCF5` bytes, SHA-256 `D101952A...ABCACDB`: cursor reset, `inc [rdi+0x14]` after each selector call (`0x11BB4A`), cap 4000, output to `+0x934/+0x936`. |
| Data | path manager `0x60AD660`: queue `+0x155F6C` (int tile ids), rows `+0x28F3EC` (short), tail `+0x155F44`; tribe manager `0x7CC6720`: output `+0x0C`/`+0x10`, cursor `+0x14`; row table `0x402FF2C` (int, index row * 3) | Read and written exactly as `0xE1D30` reads and writes them. |

No pattern fallback: the bound is a replica of one selector branch and depends on the four audited bodies; the contract
is the SHA-256 of each body in the unmodified load image. A mismatch leaves `ladderFloodSlotBound` false, logs an error
and also keeps the slotless-ladder flood admission (`TryAdmitLadderFloodMembers`) off, so such group moves are rejected
as in Vanilla. On a new DLL repeat the audit of the four bodies, update the hashes and run `LadderFloodSlotBoundTests`
in `tests/Engine` (selector transcription, stale-entry counter-check, installed-DLL contract).

### Native group flood distances and Assassin slots

`NativeGroupFloodCorrections.cs` uses the same fixed image `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Only `0x11B520` directly calls `0x119EE0` (at `0x11B9C5`) and `0xE0AC0` (at `0x11BB1E`). Both new entry detours
use a 10-byte Indirect span. The writer takes `(tribeManager, tribeId)` and returns void. The structure selector
takes `(pathManager, spacing, x, y, distanceLimit)` and returns a tile ID or zero. Audit all call sites, the
`0x119F90` ordinal lookup, `0x119E30` cap writer, `0x123460` ordering, all three selectors and their queue writers
(`0xDA590`, `0xDAFD0`, `0xD9C40`) before changing the fixed-image binding.

After a genuine `0x124740` override the writer uses the recorded flood generation to qualify the distance grid
at `0x5225B10` against the stamp grid at `0x52C2550`. It preserves the native active and exclusion tests.
An unstamped member receives the cap writer's source `+0x932` at `+0x93A`, relative to the unit manager plus
its 1-based ID times `0x490`. No command frame survives dispatch. Native unit repair includes the result.

Both Assassin selectors use the same target-seeded queue as the standard selector. A stale hit is treated as
the native zero return and restores the tribe manager output triple so that the caller owns the standard
fallback. The readiness checks use the published entry spans and the two optional simulation agreements.
No additional APIShared resync records are registered by this correction.

For the paired group regression use `MP-pathfinding-target-ladder` on both peers, add `group-flood` as the
second argument to `ArmPairedTargetLadder`, and set the host's `EnableImprovedManualUnitCommands` to `false`.
The test calls the native group routine on both peers at the same tick, compares all archer targets and
distance words, and waits for an archer to reach the wall and the next checksum interval to elapse.


### Shared command runtime: address inventory and recovery contract (moved from MoatMove, 2026-10-30)

Feature owner: the shared command runtime (`src/UnitCommands`). The engine registers only as its traversal provider
and owns none of these entries. Reference SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Until 2026-10-30 this inventory was kept in
MoatMove's `UpdateToNewDLL.md` with references to MoatMove's former copy of the runtime; the source locations below
are the current ones (`NativeDetourContracts.cs` remains the function-prefix catalog, see "Command engine ownership").

#### Resolution, signatures and failure contracts

- Named function targets use their `*Pattern` constant and `UnitCommandPathRuntime.Resolve`. On the reference hash the
  bytes at the reference RVA are used first; otherwise `Shared.NativePatternResolver` searches executable PE sections
  for one match. `Resolve` additionally requires the resolved RVA to equal the reference.
- The group movement helper at `0x117C70` has a three-match fallback pattern; a fallback attempt fails closed.
- Observer entries use inline exact byte strings plus an executable-section uniqueness check; a changed entry fails
  before installation. Reconstruction at `0xE32B0` validates all 56 bytes including its call to `0xE1640`; its detour
  target is the function entry, not that call site.
- Call-site entries validate complete five-byte `E8` instructions and signed relative targets. Cursor gate and consumer
  entries are validated read contexts, not global patches.
- Fixed data/table RVAs, manager prefixes and unit/tribe/moat/path-buffer offsets have no semantic relocation fallback;
  a code pattern does not prove these layouts. Keep the dependent features hash-gated on an update.
- Initialization failure logs an error and rolls back only an unpublished candidate; optional cursor/attack/work groups
  fail independently and can leave ordinary movement installed. Inspect every group in a test.

#### Pre-builder recovery inline hook (`src/UnitCommands/Movement/NativeMovementRecovery.cs`)

The only inline hook of this group is `[0x19664B, 0x196659)`, exactly 14 bytes: `33 C0 8B D6 48 89 05 8E 70 F1 05 49 8B CF`
(`xor eax,eax; mov edx,esi; mov [RIP+...],rax; mov rcx,r15`). RedBird's installed implementation decodes at least
max(requested length, 14) whole bytes; the decode-only installed-assembly test confirms `DisplacedByteCount = 14`.

RSP is aligned at the site. RSI/RDI/RBP/R12-R15 stay live and ABI-preserved; volatile GPRs and flags are dead on both
audited continuations, and the containing function has no XMM operands. The adapter reserves 0x30 bytes, reads the
original start coordinates at the adjusted RSP+0xA0/+0xA8 before writing the argument slots at RSP+0x20/+0x28, and
passes manager R15 and the 1-based unit ID ESI. A positive callback branches to the original buffer initialization at
`0x196585`; otherwise all displaced instructions are replayed and RedBird returns to `0x196659`. The emitted 73-byte
body is decoded and checked in the engine harness (`tests/Engine`) ("actual recovery emitter assembled and decoded"), including its
RIP-relative store. Local branches and the hash-matched baseline cross-references show no entry into the span's
interior. Recheck instruction, branch and ABI contracts on any native or RedBird update.

#### Address inventory

Names follow the source constants; they are not an independent proof of native parameter semantics.

| Source symbol / derivation | Reference RVA | Current source |
| --- | --- | --- |
| CentralMovementPlanRva | `0x18E1E0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| TribeFloodFillMembershipRva | `0x124740` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| FirstGroupUnitOnCompletedMoatRva | `0x117BC0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| GetGroupUnitIdRva | `0x119F90` | src/Formations/FormationRuntime.State.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| GetTribeMovementModeRva | `0x117C70` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| OrdinaryMovementGroupModeCallRva | `0x11B736` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| GroupMoatModeCallRva | `0x11B666` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| UnitStandingOnCompletedMoatRva | `0x196840` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| RegionReachabilityRva | `0xE7C40` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorReachabilityRva | `0xE9FF0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorTilePairFallbackSelectionRva | `0x196870` | Entry owned by the Script Extender; its six call sites are adapted in src/UnitCommands/Integration/AssassinSelectionAdapters.cs (see "preserve native ground cursor permission") |
| SelectionCanDigMoatRva | `0x191C00` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| SelectionCanDigMoatCallRva | `0x8D3CE` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorTilePairReachabilityRva | `0xE2CA0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| GetRepresentativeSelectedUnitRva | `0x18D460` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorRegionPrecheckRva | `0xE9D90` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| PathBuilderRva | `0xF4930` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| GroundPathBuilderRva | `0xDA590` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AlternativePathBuilderRva | `0xDB650` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| GetMoatIdAtTileRva | `0x69560` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackApproachFloodBuilderRva | `0xDBC60` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingApproachBuilderRva | `0xDA020` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingCandidateConsumerRva | `0x123090` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| RegionPairReachabilityRva | `0xE2610` | BugfixesAndQoL/src/AI/Prebuilt/AIPreplacedBuildingFixRuntime.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackApproachFloodCallRva | `0x11EE47` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackApproachFloodAlternativeCallRva | `0x11F46B` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingApproachCallRva | `0x11FF9A` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingCandidateConsumerCallRva | `0x11FFA7` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingCandidateConsumerAlternativeCallRva | `0x1206DF` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingCandidateConsumerForceCallRva | `0x120CCD` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackFloodRegionPairCallRva | `0xDBF0D` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackFloodTilePairCallRva | `0xDBF33` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingApproachRegionPairCallRva | `0xDA1F9` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingApproachTilePairCallRva | `0xDA232` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingApproachAlternativeRegionPairCallRva | `0xDA47C` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingApproachAlternativeTilePairCallRva | `0xDA4B1` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| OrdinaryMovementLadderPrecheckCallRva | `0x11B768` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| OrdinaryMovementLadderReachabilityCallRva | `0x11B785` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingConsumerFallbackBuilderCallRva | `0x123102` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingConsumerGroundBuilderCallRva | `0x12312C` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingCursorReachabilityRva | `0xB70C0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| BuildingCursorReachabilityCallRva | `0x8DFF6` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CombatFinishResumeRva | `0x1853F0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CombatFinishPostCombatCallRva | `0x18540D` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| PostCombatRepathRva | `0x1976C0` | src/Assassins/AssassinCombatResumeNativeDefinition.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| PostCombatMoveHereCallRva | `0x19772B` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorMoveStagerRva | `0x195E30` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeSpecialStructurePredicateRva | `0x107160` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeSpecialStructureContextRva | `0x32DE440` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeBuildingTypeBiasRva | `0x64CCCDE` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorMoveStagerRegionPairCallRva | `0x195F46` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0x8F7BA` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0x8FD3C` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0x8FDC6` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0x8FE54` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0xE7F60` | src/UnitCommands/Native/NativeDetourContracts.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| DirectFillApproachRva | `0xE7F60` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| DirectFillApproachRegionPairCallRva | `0xE81EB` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| DirectFillApproachCommandCallRva | `0x120E9D` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| MovementTerrainPhaseRva | `0x19B506` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| MovementCadenceRva | `0x184203` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| MovementSubstepRva | `0x1855A0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| MovementAdditionalSubstepsRva | `0x1857AA` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| MoatPathConsumptionReadRva | `0x185934` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| MoatPathConsumptionPersistRva | `0x19670C` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorCurrentTileFlagGateRva | `0x8F388` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorCurrentTileFlagGateJumpRva | `0x8F393` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackUnitPairGateJumpRva | `0x8D72B` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackBuildingPairGateJumpRva | `0x8E2C6` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| AttackAlternativePairGateJumpRva | `0x8E557` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| TileFlagsRva | `0x48F71B0` | src/Assassins/AssassinPathfindingRuntime.cs, src/Formations/Markers/LargeMoveTargetMarkerRenderer.cs, src/TroopMovement/MountedStockpileMovementPatch.cs |
| MovementTargetAvailabilityRva | `0x3A11EA4` | src/Formations/FormationRuntime.State.cs, src/TroopMovement/MountedStockpileMovementPatch.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeMovementMaskRva | `0x51890D0` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| RowLookupRva | `0x402FF2C` | src/Assassins/AssassinPathfindingRuntime.cs, src/TroopMovement/MountedStockpileMovementPatch.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeBuildingLayerRva | `0x4B6AA50` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeHeightLayerRva | `0x4DDD350` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeDirectionMaskRva | `0x312620` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorTargetXRva | `0x3A11E2C` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| CursorTargetYRva | `0x3A11E30` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| PathRegionGridRva | `0x50EC690` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| MoatPathModeRva | `0x60AD6E4` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativePathManagerRva | `0x60AD660` | BugfixesAndQoL/src/AI/Economy/AIBuildingTemporaryAccessClassifier.cs, src/Formations/FormationRuntime.State.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeUnitManagerRva | `0x67E8400` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| NativeTribeManagerRva | `0x7CC6720` | src/Formations/FormationRuntime.State.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0xDB29A` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0xDB2EC` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0xDB37A` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0xE1856` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0xE18DF` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Inline expression / observer / address array | `0xE195B` | src/UnitCommands/Runtime/UnitCommandPathRuntime.State.cs |
| Module-relative expression | `0xE32B0` | src/UnitCommands/Native/NativeDetourContracts.cs, src/UnitCommands/Runtime/UnitCommandPathRuntime.Initialization.cs |
| Module-relative expression | `0x51D75F0` | src/UnitCommands/Moat/MoatPlacement.cs |
| Module-relative expression | `0x9302C4` | src/Formations/FormationSpeechNative.cs, src/GateRouting/DiagnosticCallbackAdapterEmitter.DevDiag.cs, src/GateRouting/NativeAssassinMovementDiagnostics.DevDiag.cs |
| Inline expression / observer / address array | `0x118E00` | src/Formations/FormationRuntime.State.cs, src/UnitCommands/Moat/MoatPlacement.cs |
| Inline expression / observer / address array | `0x181890` | src/UnitCommands/Moat/MoatPlacement.cs, src/UnitCommands/Native/NativeDetourContracts.cs |
| Inline expression / observer / address array | `0xF03C0` | src/UnitCommands/Moat/MoatPlacement.cs, src/UnitCommands/Native/NativeDetourContracts.cs |
| FindMoatWorkTargetRva | `0x69D60` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| ResolveMoatWorkTileRva | `0x6AF60` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| HasFillMoatApproachRva | `0x6C490` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| FillApproachCallRva | `0x69EE6` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| DigStandingOnMoatCallRva | `0x69F91` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| DigRegionSearchCallRva | `0x69FE3` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| DigRegionPairCallRva | `0x6A014` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| DigAlternativeRegionPairCallRva | `0x6A0C2` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| MovementPlannerLowFlagGateRva | `0x196464` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| MovementPlannerStructureFlagGateRva | `0x19648D` | src/UnitCommands/Moat/UnitCommandPathRuntime.WorkTargetState.cs |
| Inline expression / observer / address array | `0xE1D30` | src/Formations/FormationRuntime.State.cs, src/UnitCommands/Formation/NativeFormationSlots.cs, src/UnitCommands/Moat/MoatPlacement.cs |
| Inline expression / observer / address array | `0xE0970` | src/Formations/FormationRuntime.State.cs, src/UnitCommands/Formation/NativeFormationSlots.cs, src/UnitCommands/Moat/MoatPlacement.cs |
| UnitTypeUpdateDispatchRva | `0x18410C` | src/TroopMovement/SynchronizedMovementCadencePatch.cs, src/UnitCommands/Movement/NativeMovementCadenceResolver.cs |
| Module-relative expression | `0x64CCED2` | src/UnitCommands/Movement/NativeMovementRecovery.cs |
| Inline expression / observer / address array | `0xD90D0` | src/UnitCommands/Movement/NativeMovementRecovery.cs, src/UnitCommands/Native/NativeDetourContracts.cs |
| Inline expression / observer / address array | `0x59210` | BugfixesAndQoL/src/MoatTerrain/NativeDefinition.cs, src/UnitCommands/Movement/NativeMovementRecovery.cs, src/UnitCommands/Native/NativeDetourContracts.cs |
| Inline expression / observer / address array | `0x61E70` | src/UnitCommands/Movement/NativeMovementRecovery.cs, src/UnitCommands/Native/NativeDetourContracts.cs |
| Inline expression / observer / address array | `0xDAA50` | src/UnitCommands/Movement/NativeMovementRecovery.cs, src/UnitCommands/Movement/TraversalProvider.cs, src/UnitCommands/Native/NativeDetourContracts.cs |
| failureRva | `0x19664B` | src/UnitCommands/Movement/NativeMovementRecovery.cs |
| Module-relative expression | `0x196585` | src/UnitCommands/Movement/NativeMovementRecovery.cs |

#### Preview map-edge handling, 2026-10-31

Reference native SHA-256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2; no new RVA or hook. FootprintMarker.TryApply returns false with a default result when any XY cell is outside the 800-axis buffer or native validity mask. Full-footprint validation still precedes every construction-grid write; packed-row overflow, invalid packed indices and unsupported scales remain contract errors. The callback clears its captured ground snapshot on a skipped footprint without disabling readiness or activation. The next complete footprint is sampled normally, and Vanilla Original still runs exactly once.

Client evidence: CenterOfPower.map, 2026-10-30 14:11:18.354, BUILD_PREVIEW_CALLBACK_ERROR. The user reproduced with apple farm and quarry below their BuildingLimit caps. Do not attribute this reproduction to an exhausted limit. Vanilla's validator (0x78768..0x7879D -> 0x798D1) writes state 2 for invalid footprint coordinates/mask; 0x5DD70 normally omits that state. The Extender's post-validation overrides can replace it, but the concrete mapper/XY/state transition was not logged, so the reason this particular callback passed admission remains unresolved. Geometry is checked independently of that admission state.

Regression: existing BuildPreview.Tests production memory fixture covers all seven supported mappers, first/last invalid mask cells, both coordinate axes including extremes, valid-edge-valid recovery, unchanged complete-placement sampling, and fatal corrupt-row/scale contracts. Existing snapshot tests cover retirement and generation safety. This is offline evidence, not in-game acceptance; retest apple farm and quarry below and at their building limits.



## Profile-aware surface routing (2026-11-13)

- Owner: shared route core, unit-bound output validation and hazard movement.
- Reference native SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
- Building surface whitelist: RVA `0x2E68D0`, Int32 indexed by signed building type.
  Two independent code anchors pin it: F32B0 `0xF34E9` bytes
  `44 39 94 8A D0 68 2E 00`, and DCD60 `0xDCDFE` bytes
  `41 83 BC 83 D0 68 2E 00 00`. The type reader `0xDCDF5` bytes
  `4A 0F BF 84 19 DE CC 4C 06` corroborates the existing building basis
  `0x64CCCDE` and record stride `0x32C`. No new hook or executable patch.
- The complete unit-command runtime remains reference-hash bound. No unknown-DLL
  structure/table fallback is claimed: the two predicates and restricted-type
  switch must be re-audited as a single contract before admitting a new hash.
  An incompatible image retains native behavior; never reuse the old whitelist RVA.
- Update audit: F4930 profile argument/branch; F32B0 versus F3060; DAAC0/DA590;
  E1640 surface count; DB650 and its native unsafe fallback; 196280 publication;
  1855A0/DCE60/DCD60 consumers; SE surface bypass; building/Goodsyard exceptions.
- Native route-core ABI (currently `0x04000012`, see "Route straightening" below)
  and managed adapter must ship together.
  New surface write/update exports carry one metadata byte per map node; task
  and single-route functions carry the class explicitly after moat cost.
- Classes are private ABI integers: `0=Any`, `1=LargeSearch`,
  `2=RestrictedMovement`. Metadata uses `0x80=valid`, `0x01=Large allowed`,
  `0x02=Restricted allowed`; all other bits are rejected. Unknown metadata
  denies entry for classes 1/2. The starting node is not filtered.
- `mma_surface_write(ctx, first, count, byteValues, changed)` and
  `mma_surface_update(ctx, nodeIds, byteValues, count, changed)` validate the
  entire input before mutation. Writes and searches share the existing
  serialized calling contract. Native task/field freshness includes the
  selected class's permission revision; Any is unaffected by surface changes.
- Managed metadata uses existing map initialization, tile-dirty notifications
  and bounded refresh work. Live route audits and the final unit-bound output
  guard read current permissions even while a metadata resweep is incomplete.
  Qualified routes and their audit memos carry the selected class's revision;
  reuse checks it independently of friendly-moat traversal being enabled.
  The other F4930 caller 18E1E0 uses a probe buffer and is deliberately excluded
  from the unit-publication guard. E32B0's sole caller is 196280.
- See native baseline `MOVEMENT_SURFACE_PROFILES.md` for predicates and evidence.

### Deterministic counted memory budget (private ABI `0x04000011`)

The context partitions its existing counted `Vec`/`Alloc` buffer limit into one
persistent store budget (player masks, surface bytes and stored fields) and nine
logical workspaces: one caller scratch and eight batch banks. Each workspace has
the same fixed quota, independent of the physical worker count. Its quota is the
larger of `min(32 MiB, limit/16)` and the whole-MiB ceiling of
`13*nodeCount + 512*sizeof(Vec<int>) + 1 MiB`. The persistent store receives the
remaining budget. Child allocators also debit one root counter; counted live bytes
cannot exceed the original total limit. Existing bounded `std::vector` containers
such as route bytes, enclosure stamps and task starts remain outside this counter;
the limit is not a claim about total process RAM.

At the production 768 MiB limit, the partitions are nine 32 MiB workspaces and
480 MiB for masks/surfaces/stored fields. The eight banks are constructed with the
context, and `Scratch.local` serves both main fields and query work; there is no
second set of worker search grids. A 64 MiB, 800-by-800 context cannot fit the fixed
minimum partitions and returns `NoMemory` with a null context uniformly.

`mma_step` and `mma_query_batch` use fixed batches of at most eight logical jobs.
Job index selects its bank; physical workers only schedule those jobs. Accepted
thread arguments remain 1..64 and execution clamps to eight. Stored main fields
are admitted on the calling thread in task-ID order, and batch errors are reduced
in input order. Thus workspace capacity history and internal-budget fallback do
not depend on physical worker counts or scheduling. Ring entries are cleared by
RAII after success and exceptions. Subanchors are published only after their
complete stored field exists; a failed mask rewrite retains the previous mask.

The default native build executes the production regression suite. The
2026-11-13 ABI11 run passed 238,555 assertions, including 1/2/4/8 workers with
different warmup histories, tight-store admission and routes, all three search
exception/reentry paths, and failed subanchor publication/retry. Under the tested
768 MiB/288-task pressure, every worker variant admitted 192 tasks and failed 96,
with identical route outputs and counted peak 598,563,448 bytes. Evidence:
`.work/a/pf-surface/001/native-abi11-tests.log`. This proves the tested internal
budget contract; actual multiplayer acceptance is a separate requirement.

### Route straightening (private ABI `0x04000012`, TODO G10)

`StraightenRoute` post-processes every route the core finds (field descents,
local box and via-anchor answers, sub-anchors, sub-single and single routes). It
replaces route sections by the same raster ray as `TryDirectGroundRoute` when
every ray edge exists in the task's traversal view (directed edges, ground-only
dry edges, surface class) and the ray's summed entering costs are at most the
replaced section's exact cost. Routes therefore never become more expensive or
longer; via-anchor and box-margin detours can become cheaper. It reads only the
core's own masks, no game memory, and is a pure function of route and mask, so
batch and thread-count determinism is unchanged. A deterministic work cap of
`16*steps+64` walked cells keeps the remaining route unchanged when exceeded.

The ABI change is only the counter block: `StatCount` grew from 26 to 32
(`StraightenRoutes`, `StraightenRays`, `StraightenSegments`, `StraightenSaved`,
`StraightenCapped`, `StraightenNs`). `mma_stats` rejects shorter buffers, so
`AnchorRouting.AnchorNative.StatCount`, the contract constant and the native
regression check move together. No game RVA, hook or saved data is involved.
Offline evidence and costs: `Findings/RouteShape.md`; benchmark tool:
`tools/RouteShape/Run-RouteShape.ps1`.

### Enemy drawbridge closure (2026-11-17, `src/GateRouting/DrawbridgeDeckClosure.cs`, `GateTopologySnapshotProvider.cs`)

Setting `EnableEnemyDrawbridgeClosure` (host, child of `EnableEnemyGatePathfindingFix`). Lowered
drawbridges in front of gatehouses count as raised for the route planning of every player the
gate does not admit. Two parts that are only consistent together (`DrawbridgeDeckClosure.IsActive`):

1. **Region closure** (`DrawbridgeDeckClosure`) registers with APIShared's
   `NativeGateTopology` during LibraryLoaded. Pathfinding checks its setting
   when opening a new search window. APIShared's `DrawbridgeTopology` and
   `PathDirectionJournal` handle geometry and exact direction-byte restoration.
   - `0xC4BF0` temporarily close (1) / open (2) / restore (0) all gates, `void(buildingManager, mode)`.
     After every mode-1 call lowered decks in front of a gatehouse portal are cut from all
     non-deck neighbours; the gate aperture edge (Vanilla's own open value from `0xD8CE0`) and
     the near abutment edge are re-added. Every changed direction byte is restored before the
     next `0xC4BF0` call (also when the setting changed in between).
   - `0xF4540` per-tick portal refresh, `void(pathManager)`. After the native refresh, an open
     gate's coupled bridge is walked from its aperture through mutual live direction bits
     within the footprint. The scan includes support tiles and all eight directions along
     the rim, deduplicates positive regions and requires a reachable deck cell. A distinct
     region on the opposite, unbridged side requires a traversable aperture too.
   - A and B retain their side assignments. C can represent another landing only when its
     previous corridor region is already in A or B. `0xE2610` and `0xE2F60` use the three
     fields as a set under the existing gate access checks. `0xDF720` associates A and B
     with the entry and exit coordinates and tests C for positivity. The native refresh
     restores the original fields on the next pass. A closed gate, an ambiguous crossing
     into another structure connection or a region set too large for the record retains
     the three-tile landing lookup.
2. **Deck entry mask** (`GateTopologySnapshotProvider`, owner: gate routing route policy): for
   every player the gate does not admit, all edges INTO the deck of the gate owner's live
   drawbridge are cleared (edges out stay open). Covers routes that stay inside one region
   (second way into the castle). Fingerprint mixes the closure state and the deck cells.

Reference image: `CrusaderDE.dll` SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The whole feature is hash-bound (`isFixedLayoutHashValidated` from the plugin plus the constant
in the class): on any other build one `PATHFINDING_DRAWBRIDGE_CLOSURE_INACTIVE` error is logged while the closure is wanted,
nothing is hooked or written and the mask stays off (gatehouse masks unaffected). No pattern
fallback: several data tables below have no independent second anchor.

| RVA / offset | Meaning | Source |
|---|---|---|
| `0xC4BF0` entry `48896C2418 4889742420` | hooked, 10 displaced bytes; no branch into the span | capstone 2026-11-16 |
| `0xF4540` entry `48895C2408 57` | hooked, 6 displaced bytes; no branch into the span | capstone 2026-11-16 |
| `0xD8CE0` entry `48895C240848896C2418` | called `void(pathManager, buildingId)` twice per gate (state 0, then 2); bytes compared afterwards | 0xC4BF0 |
| `0x64CCBB0` | building manager, record = base + id*0x32C (1-based ids); count at +0x50 | loop bound in 0xC4BF0 |
| record +0x12C / +0x12E / +0x132 | alive state / type / owner | 0xC4BF0, 0xB9330 |
| record +0x14A / +0x14C / +0x154 / +0x15E | tile X / Y / footprint size / variation (gate axis `== 0x50`, bridge orientation 0/2/4/6) | 0xD8CE0, 0x645C0 |
| record +0x224 | ordered occupied tile ids (uint[25]) of a drawbridge, mapper order (managed `r_OccupiedTileIdsArrayBegin`) | 0x739C0 |
| record +0x2FE / +0x32E | gate state byte (2 = closed) / portal record id | 0xC4BF0, 0xD8040 |
| `0x60AD660` | path manager; portal record at +0x2024 + id*0x204 (ids 1..[0]-1, max 199) | 0xF4540, 0xD8510 |
| portal +0 / +4 / +0xC / +0x24 / +0x30 / +0x34 / +0x38 | state / class (3 big, 4 small gatehouse) / building / entry tile / exit tile / region A / region B | 0xD7E90, 0xD8040, 0xE2610 |
| portal +0x18 / +0x1E8 | enabled / region C (gate floor before the mod refresh) | 0xD7E90, 0xD8040, 0xE2610, 0xE2F60, 0xDF720 |
| `0x51890D0` | direction byte per tile; bits 01 N, 02 NE, 04 E, 08 SE, 10 S, 20 SW, 40 W, 80 NW | 0xE49D0 |
| `0x50EC690` | PCL (region) per tile (ushort) | 0xE49D0 |
| `0x48F71B0` | tile flags (uint); `0x40000000` = raised drawbridge deck | 0x645C0 |
| `0x4B6AA50` | building id per tile (short) | 0xB9330 |
| `0x5F011A0` | moat task index per tile (ushort, read by 0x69560); nonzero decides the deck cells | 0x69560, 0x645C0 |
| `0x2D1A30` | drawbridge mapper, 25 Int32 per orientation/2 (stride 100) | 0x645C0 |
| `0x402FF2C` | packed row table, 12-byte entries; checked at installation against the Extender's `GetTileId` | 0xD8CE0 |

- Domain constants are compared with Extender symbols at installation: `STRUCT_GATE_MAIN..WOOD`
  must be 0x2D..0x2F (the selection 0xC4BF0 uses), `STRUCT_DRAWBRIDGE` 0x31, `AliveState.IsAlive` 2.
- Entry bytes are checked in the unmodified load image and live (another hook owner = fail-closed);
  each published hook is validated (scheme, displaced length, `FF 25` patch, pointer slot).
- Vanilla facts: `_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/DRAWBRIDGE_REGION_CLOSURE.md`,
  `PORTAL_TABLE.md`, `DRAWBRIDGES.md`. The former acceptance testmod `Testmods/EnemyBridgePathTest`
  (including its `history/`) was removed on 2026-11-17; restore it when needed with
  `git checkout 582d6e57f -- Testmods/EnemyBridgePathTest`.
- Update check (new DLL hash):
  - re-audit 0xC4BF0, 0xD8CE0, 0xE49D0, 0xF4540, the gatehouse portal handlers (table `0x3125D0`),
    0xE2610/0xE2F60 and 0x645C0/0x739C0 against the layout above, including all callers of
    0xC4BF0 (0x57330, 0xD95E0, 0x113BC0, 0x113E00, 0x113F60, 0xE49D0) and that nothing writes
    the direction grid inside a closure window;
  - confirm that the native direction filters still apply the mask on the departure tile;
  - update RVAs, entry bytes and the reference hash together and run `build.bat /nopause`;
  - for the in-game acceptance restore the former testmod (see above), adapt its read-only inspector
    to the new layout and run its `bridge-<save>` scenarios (saves `test_gates_bridge*.sav`).

#### Optional ground portals at lowered drawbridges (2026-12-09)

`EnableDrawbridgeGroundPortals` is a host setting, defaults to off, and requires
the enemy gate and drawbridge-closure settings. `DrawbridgeDeckClosure` keeps
the existing `C4BF0` cut and restoration journal and the existing `F4540`
A/B/C projection. After the native portal refresh and that projection, it
collects extra ground transitions for an open gate with a valid native entry
and live coupled lowered deck. The collector walks the bridge footprint using
reciprocal direction bits and retains an actual adjacent tile pair for each
cross-PCL deck or deck-to-support edge. It uses both portal sides and publishes each reciprocal witness in both
directions. A transition
carries the live gate ID and global ID, the reciprocal aperture pair, and the
player mask from the current immutable gate access snapshot. Identity, owner,
capturer, live alliance masks and the gate-rule revision must agree. APIShared
`GroundPortals` binds the resulting transitions to the current world and
component generation. An unavailable or stale provider leaves the legacy
routing in effect.

For bridges with a native gate record, the legacy cut can put the deck and
corridor in the same component. Both directions therefore use the same gate
permission. A neighboring different gate or bridge is omitted from the rim
collector, and unrelated players receive no new egress through an aliased
corridor component.

When a live gatehouse has no native record, the same provider recognizes an
aligned, same-owner bridge from the two native aperture coordinates and the
bridge footprint. A zero building slot is accepted only when there is no
active record of the same identity in slots 1–199, including records that
have been allocated but have yet to write the slot back to the building.
The ordinary flood already closes the actual gate apertures through
`D8CE0`. Each reciprocal aperture between distinct positive components
supplies its own two directed transitions when the gate reopens. The opposite
aperture can be used without its own bridge. This requires a lowered deck, the
existing owner/capture/alliance access snapshot, and the matching gate and deck
direction masks. The tile masks block unrelated players' deck ingress even when
a native PCL includes an alternate connection around the gate. The former native
coarse connectivity inside that PCL is still intact. Closed gates, raised
bridges, standalone bridges, and gates without a verifiable aperture pair
receive no new connections. The provider requests dry ladder composition from
APIShared. The existing flood and PCL allocation limit are untouched.

The guarded building-attack cursor precheck still tries its original
`E2610` ground result and can cache its ordinary rejections. An augmented
ground route may lift only that early rejection in the two modes that permit
ground. The exact native probe for the bound unit still makes the cursor
decision using its movement profile and live gate restrictions. A cached
native rejection applies again when the supplemental proof no longer exists.

The read-only Orange baseline on 2026-12-09 used the original provider only.
Archer 925/661 started in component 67 and gates 247 and 49 were open in
native slots 5 and 6. The two observations had the following region numbers.

| Legacy drawbridge closure | Observation | Target PCLs | Native A/B/C in slots 5 and 6 |
| --- | --- | --- | --- |
| On | [756b526072dc](../.work/a/orange-baseline/001/756b526072dc/LogOutput.log) | 92 and 94 | 1/67/67 |
| Off | [720fc571bc73](../.work/a/orange-baseline/001/720fc571bc73/LogOutput.log) | 70 and 70 | 1/70/67 |

In both runs the observed physical connections stayed the same through 500
ticks and the seven recorded moat jobs stayed at progress zero. The observation
issued no digging order. A later matched run issued the jobs and observed
[7/7 completed with the first provider](../.work/a/orange-baseline/001/101f905fa450/LogOutput.log)
at 1,700 ticks and [0/7 with legacy routing](../.work/a/orange-baseline/001/95ad683bf3cc/LogOutput.log)
at 2,400 ticks. Those runs preceded the reverse witness and no-slot changes.
For a new native hash re-audit the
artificial cut and portal refresh above, the live direction and aperture
witnesses, the gate-access publication and the early cursor rejection path.

### Building attack cursor with friendly-moat traversal

Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The managed building-approach fallback reads the current native command input
inside the existing `SimulationRunScope`. It keeps the original B70C0 height and
perimeter path. It installs no input hook and does not change or consume input.

| Producer | Consumer | Read-only global |
|---|---|---|
| `DLL_TroopSelection` 0x879BF, dword from ECX | `DLL_RunTick` 0x868F0 loads dispatcher argument 1 | 0x8EBA98, mouse state |
| `DLL_TroopSelection` 0x879D1, byte from R8B | `DLL_RunTick` 0x86910..0x86925 loads dispatcher argument 5 and calls 0x8C5F0 | 0x8EBA9C, right release |

The window signatures are checked in both the loaded reference image and live
code. Re-audit both producers, the complete dispatcher argument setup, the
release branches for both control schemes and the clearing at RunTick end on a
new native version. Left state 3 or a nonzero right release finishes an
otherwise pending query synchronously. An unvalidated input binding or a call
outside the tracked run retains the existing candidate-by-candidate path. The
budget is per engine run, including paused runs that still dispatch cursor input.

#### Shared Assassin cursor reachability (2026-12-06, contract `0x01000004`)

`bfq_assassin_cursor_reaches` resumes a reverse flood from the current cursor target over the existing Assassin edge predicates. The caller invalidates this field on a new target, mission, tick, placement revision or climb-endpoint policy. Its queue and seen tiles are independent of the simulation's route fields. Exhausting it can reject any unseen selected Assassin without running that unit's native planner. A seen start still needs the exact unit probe and the current gate policy. The native cursor result and the synchronized command own their respective permissions.

### Manual movement probe through installed ladders

Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
`ManualLadderProbe` uses the existing `18E1E0` scratch snapshot and no new native
hook. The passive `E2610` observer retains the next PCL for the one pending
player/source/target/mode query. At a failed final-tile probe, manager `+0xC0`
must select the ladder-inclusive path and `DF720` must have written the approach
X/Y at manager `+0x18/+0x1C`. Both must match a type-1 record in the bounded
live table refreshed by `F4540` and `D7D50`. `196280` instead plans the first leg
via `F4630`, which reserves one of 50 actor slots. The probe checks the dry legs
and capacity without invoking `F4630`. The existing snapshot restores the unit
and path manager after all legs.

When `DF720` finds no ladder from the current PCL, its native fallback may
select an open class-3 or class-4 gate whose opposite side is the next PCL.
That fallback writes the **far** XY to the same manager fields. The probe
uses the native live-table order, actor class permission, building identity,
and the 50-slot limit to match that result. A fresh dry probe must reach the
far endpoint before evaluating the remaining route from that endpoint in
scratch memory. Each portal slot is visited at most once per proof.

For a dry IncludeAll probe, APIShared can capture the real ladder chosen by
DF720 even when its approach belongs to a later region reached through an
additional drawbridge connection. Pathfinding checks the live slot, serial,
subject, direction, components and endpoints, then runs the dry builder to the
actual approach and proves the remaining route from the ladder exit in the
existing scratch snapshot. Group and cursor region rejections can request this
exact proof for the individual actor. They never cache its result as a shared
region answer. Ladder-only and wet-prefix admission keep their existing rules.


A verified additional moat route can end at an installed ladder. `E7C40`
already runs inside the moat branch of `196280`. For the exact command and
current actor, its result supplies the proved dry entrance component to
`E2610` and `DF720`; the actual start coordinates stay unchanged. `DF720`
chooses by the maximum axis distance from Current plus eight per participant
(`79C0`), with scores strictly below 1000 and the first slot winning ties.
Recheck the chosen slot and record identity at use. `F4630` still registers
the participant. On success `196280` uses the selected entrance as its local
movement destination. The builder receives the qualified wet route only for
that destination and its real movement start. The native command retains its
final target through the climb.

After the short live-edge cursor check, the existing friendly reverse field
can examine the ladder entrance. Selected members share one work budget per
group evaluation. The cursor pool has a third lazy field so the entrance can
continue on the next tick alongside the dry and wet fields for the final tile.
Only the ladder entrance reverse-field query enables that reserve.

On a new hash re-audit `18E1E0`, `E2610`, `DF720`, `E2F60`, `196280`, `F4630`
and `19AB10` together. Include the `E7C40` branch and `79C0` ranking for moat
approaches. Confirm table lifetime, identity and capacity checks,
selected approach fields, query direction/mode, path-manager write closure,
and the start and exit position fields. Verify physical arrival on a low wall
using an installed sole own ladder, from singleton and mixed selections. Also
verify approaches that require an open gate or a friendly moat before the ladder.

### Mixed Assassin AttackUnit dispatch

Reference SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Only `11E960` case 4 uses these adapters. The tribe target-order Pre event
qualifies the target identity and applicable members before native stores.
The stationary dry-target path tests exact approaches and can bind a
friendly-moat approach for another member when traversal is enabled. The
native builder revalidates the live plan, unit identity and final tile
before reusing that route.

For a moving target, the same handler covers the original command and
Vanilla continuation with `a6 == 1`. It calls the verified `118310`
leaf once with the live tribe-manager pointer, tribe leader, target index
and two XY outputs. Case 4 calls the same leaf at `11EDF0` after processing
the first set of recipients. The target is hostile and outside the attacking
group. The leader writes in that first pass can change attack state,
movement cursor and route length. The leaf reads the leader's current
position and effective pace, and the hostile target's current position,
effective pace and packed path. None of those inputs change in the first
pass. Revalidate the full `118310..11859C` body and live bytes when porting,
including both unwind ranges. The leaf SHA-256 on this image is
`A97B053750F6C0823C1AF591EC43690A513CA54489C92E5536A877C75C6EF2D6`.

The supplemental contact uses the predicted tile and preserves the exact
native target identity. It shares at most eight native climb probes across
the order. A recipient on the predicted target's ordinary ground component
can use a supplemental contact from a shared ground proof when the leader
is in another component. The proof checks a directed line with shared
suffixes and uses a bounded reverse field when the line ends at an
obstacle. The limits are 16,384 direct edges and 8,192 field expansions
per command, including contact rotations. If the shared proof produces no
ordinary witness, one isolated dry native probe can verify a contact for
one ordinary recipient on the predicted target's component. Each extra
ordinary recipient gets a distinct score-1 contact only if the live native
placement is empty. A native movement-only placement keeps its original
continuation. The engine owns path construction, target publication and
continuation. Native ranged publication retains its own path and target
rules. An ordinary companion is excluded before its old order is touched
only when the dry native region query rejects access, every potential
native contact lies inside that target region, and the companion has no
applicable additional friendly moat traversal. Every active-adapter
decision verifies the target arguments that reached the actual native
frame after Extender Pre subscribers have run.

After the Assassin has crossed, the mixed tribe's native leader can still
be in the original component. The same native reissue can supply an
ordinary ground contact for the Assassin already on the target's side
when the leader is proven excluded. This applies to the predicted tile
while the defender moves and its current tile after it settles. The
contact uses ordinary movement mode, with no second climb authorization.
When the Assassin is already the native leader on the target's side, the
reissue keeps Vanilla's positive assignments and applies only proven
ordinary exclusions. A predicted target still on a wall uses the same
exact crest contact rules as a stationary target there. A prediction on
ordinary ground uses the ground rules. An unknown contact component
leaves the affected recipient to Vanilla.

| Displaced span | Command frame | Decided continuation |
|---|---|---|
| `11EBE6..11EBF5` | EDX is the active unit ID | Excluded member goes to `11ED82` before the two-word reset at `11EC00`. The BugfixesAndQoL healer classifier starts at `11EBF5` |
| `11EF87..11EFBB` | R10D is the same member's ID, R15 points to the native candidate score | An exact attack tile goes through the native tile-to-X/Y calculation and the score-1 fallthrough at `11EFBB`. Moving supplements preserve R15 at `[rsp+0x78]` and mark `[rsp+0x44]`. Exclusions go to `11F11D` |
| `11F052..11F060` | `[RSP+0x48]` is the current member's ID | An exact Assassin climb supplies the successful result of the all-Assassin check, and the original branch writes `manager+0x88` |
| `11F11D..11F12B` | The high dword of the nonnegative tribe offset at `[rsp+0x40]` is the marker | Restore the saved iterator after a moving supplement and clear the marker before the original tribe lookup and loop test. Fixes can suppress the preceding native increment at `11F0E5` |

Re-audit the case-4 eligibility and type maps, full spans and incoming
branches, `DBC60`'s score-1 height and radius, and the mode and start
contract in `196280`. Verify single and mixed real clicks, synchronized
commands and native reissues with movement across regions. Check the
blocked member's original order and damage attributable to the selected
Assassin against the exact targeted unit.

#### Exact manual wall attack and composite movement

On `FBCB9319…831E2`, `B72C0` serves both mouse-button mappings. Its call at
`B7321` treats a positive native special-selection result as a reason to
reject the ordinary wall attack. Its dry fallback checks neighboring PCLs.
The additional friendly-moat attack uses one of the four cardinal banks
used by the `DC3C0` contact pairing. The ordinary cursor still uses the
fortification movement witness when a selected member can reach that crest.
The explicit HUD attack mode uses the wall attack check directly.

For native commands 23 and 35 the sorted pairs are available at `1206E4`.
The original requested tile is in `R14D`. The ordinary ground-melee choice at
`120AAE` must keep that tile paired with its actual contact. The native ranged,
siege, and command 37 branches retain their own selection. The matching
unit and its exact approach carry the friendly-moat plan into the existing
path builder. Maintain the live byte checks and both native continuations
when porting these adapters.

Deferred move of excluded members (GRP-01). `11E960` clears the unit-row
DWORD `+0x748` (typed `+0xEC/+0xEE`) in the first member loop for every
admitted member, before the second loop decides. Two inline adapters save the
old value in a process-lifetime array indexed by unit ID (bound
`MaximumUnitCount`) and then replay the clear unchanged: building
`0x11FCC9` (`89B41F48070000 0FBF841FE6060000`, 15 bytes, returns to
`0x11FCD8`; R8 = unit ID, RDI = row, RBX = unit manager) and wall `0x1203FF`
(`89B41948070000 4C8D1DF3FBEDFF`, 14 bytes, RIP-relative image-base LEA,
returns to `0x12040D`; RBP = unit ID, RCX = row). No branch of `11E960`
targets either span interior. EAX and the flags are dead at both sites
(the next displaced instruction loads EAX; the type dispatch recomputes the
flags). The member-skip branches of the choice adapters at `0x1201F4`
(callback -1; R12 = unit ID) and `0x120AAE` (callback -1, or a pair of
another wall tile with a nonzero tile; R13 = unit ID) write the saved value
back, using RAX and RBP, which `0x120344` and `0x120BC6` reload. The
second loops repeat the four gates of the first loop (`+0x6E4`, `+0x8F8`,
`+0xA6B`, `+0x8F6`) on unchanged fields, so a restored slot was always
saved in the same call. Re-audit both loops, the gates, the registers and
the reloads at both next-member continuations on a new DLL. There is no
pattern fallback: the frame registers cannot be proven from a signature, so
a byte mismatch at either span turns its whole dispatch off with an error.

The Shift queue reconciles exact wall recipients using final Pre and real
Post. Native `120832` publishes command 23 on its ranged branch. The melee
branches at `120A14` and `120AE5` clear the command. These branches publish
state 101 (`12083F`, `120A59`, `120B30`) and their target wall tile (`120854`,
`120A75`, `120B96`). The queue requires fresh exact target payload for an
already queued member. An unchanged payload or a candidate on a neighboring
wall leaves that member's outcome unobserved. No extra hook is needed.

#### Limits observed before the combined route changes (2026-12-07)

- **Gate before a required ladder.** The segmented probe accepts only a
  selected live type-1 record for each component transition. `DF720` can
  instead choose the enabled gate fallback at `DF8F1..DF9BF`. If that gate
  is first and the full dry `18E1E0` query fails because of a later required
  ladder, the segmented check cannot authorize the route. An exact native
  dry continuation after a ladder can still take a gate when `18E1E0`
  succeeds from the ladder exit. The code confirms the missing first-gate
  proof. A controlled gate-to-ladder game case is pending.
- **Required friendly moat before a ladder.** The segmented probe uses dry
  native approach legs inside the isolated manual probe. Friendly-moat
  routing operates on tile-direction edges and does not add transitions
  from the native ladder table. A route that needs additional friendly-moat
  permission before the ladder therefore has no combined proof. Starts
  already in a completed moat take the old native `E7C40`/`18E1E0` path.
  Specific native egress successes still need a separate game comparison.
- **Moving or elevated AttackUnit targets.** `118310` uses the target's
  current tile until native path state 2, when it predicts a future tile from
  the active plan. A tested variant reused that leaf with the native leader
  and the unchanged target identity on dry points in the same component.
  The leaf writes two output coordinates and does not change the unit, route,
  tribe or path-manager state. The variant reached and damaged moving targets
  with a mixed selection. It took about 993 ms for the 2,501-member split
  cohort at the first synchronous dispatch, compared with about 4 ms and no
  Assassin contact on the baseline. At that checkpoint, the adopted
  mixed-Assassin fallback applied to stationary dry ground only. `DBC60` adds the native
  building-type height offset for its elevated contact tiles. F009-2's single Maceman attack on a
  hostile unit on the far wall had an Attack cursor and no verified damage or
  arrival. The fixture still contained an interfering hostile unit, and that
  result supplies no causal diagnosis or matched old-build comparison.

  The isolated `controlNativeA` and `controlNativeF` scenarios then confirmed
  a matched failure for that elevated unit target. The native direct attack
  is accepted in both builds, the Maceman takes the same approach `(335,155)`,
  and his old global identity is marked and deleted at `(328,161)` with full
  health. The target's health remains 10000. No matching exposed melee or
  projectile kill event was observed. The isolated click shows a climb cursor
  in both builds even though the fixture resolves the hostile troop under the
  cursor. This is separate from movement onto the wall using the same ladder.

### Surface priority and synchronized building attacks

On the reference `FBCB9319` image, the fortification choice at `0x8E207`
can join vanilla's `0x8EF81` ground path only for the ordinary command
mode and a proven route to the exact walkable roof. Re-audit the ground
entry, `0x198C40`, `0x1811A0`, scratch fields and `0x8F325` selection
adapter together. Keep the original attack flow when its check finds
no eligible movement witness.

The synchronized melee building attack uses `0x1201F4`, `0x12027E` and
`0x120344` in `0x11E960`. Re-audit native member eligibility, the seed
gate after `0x123090`, the three-word result stride and approach sentinel,
and the stack locals used by the adapter. The paired footprint must
stay intact through movement, native damage targeting and iterator
continuation. See [the complete native branch notes](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/MOVE_COMMAND_RELEASE.md).

For an ordinary dry start, `0x18E1E0` requires a positive `0xE2610` result for distinct positive path regions before the exact route search. The same test applies to the first dry leg of a native ladder route. Building attack reuses the query by player, region pair and connection mode within the command. Keep the exact proof for positive pairs, Assassin routes, wet starts and calls with policy overrides. Slotless ladder paths still qualify each unit and the exact building approach.

Attack Here uses command mode 5. Its `0x8EC62` wall check rejects a true
Assassin selection predicate at `0xB7321`. Keep that native predicate in
mode 5 regardless of any ordinary movement proof for the wall crest.
ForceAttackBuilding shares the existing synchronized melee assignment.
The manual approach override handles a validated hostile target from the
native damageability table used at `0x8E0CD`. The original forced opcode
and native special-target cases remain in effect.

The Attack Here building cursor (G14, `HudBuildingAttackCursor.cs`) is an
inline hook at `0x8E0B1` in `0x8C5F0`, reference hash `FBCB9319`, span
`498BC9E817FC0F0085C0751A480FBF843E2E010000` (21 bytes, returns to
`0x8E0C6`). It is reached only after the native distance test at `0x8E0AD`
passed, from the mode-5 branch (`0x8DC86`) and from the ordinary object
branch (`0x8E36B` to `0x8DD56`); the callback acts only in mode 5. RSI holds
building × `0x32C` and RBP representative × `0x490` on both entries. A
rejection continues at `0x8E130`, the native target of `jg` at `0x8E0AF`.
No direct jump or switch-table entry of `0x8C5F0` targets the span interior.
BugfixesAndQoL patches `0x8E05E..0x8E064` and `0x8E0D7..0x8E0DF`; keep the
span clear of both. The member roles mirror the command-36 tables of
`0x11E960`: first loop `0x121FD0`/`0x121FB0` (type − 5), building switch
`0x12202C`/`0x122024` (type − `0x2D`; gates `0x2D..0x30` and towers
`0x4A..0x4E` give ranged members the direct order at `0x11FD8A`), melee loop
`0x122060`/`0x122050` (`0x12009E` admits ranged types for command 36 only).
Re-audit these tables, the register contract and both entries on a new
DLL. There is no pattern fallback: the frame registers and the reject
continuation cannot be proven from a signature alone, so the feature stays
off with an error on another hash.

The existing `0x195E30` stager detour skips the mode-5 ground branch's
preliminary Move when improved manual unit commands are active. On this
image, `0x8F7BA` is its only callsite in mode 5. The ground release separately
stages AttackTilePosition and restores its feedback. Re-audit all stager
callers and the command-mode read before keeping this condition on a new DLL.

### Building cursor through a live ladder

On `FBCB9319`, `B70C0` supplies the exact building-perimeter candidate and
interprets the bound `E2CA0` result after its native checks. With friendly-moat
traversal active, the Fast tile field can reject a building beyond a ladder
that the native order can use. The bound pair can then use the existing native
ladder probe when the member has ladder permission and the live portal table
contains a ladder. The probe checks the entry and the continuation from the
exit to that same candidate. On a new DLL, re-audit the B70C0 pair argument
order, association with the selected actor and building, and the isolated
portal probe before retaining this path.

A completed friendly moat before the ladder requires a separate first leg.
The building command qualifies that leg for the exact native perimeter target.
The Extender can expose the internal `196280` call as `UnitMoveHere`. Its frame
must match the actor and perimeter target. The same plan can also serve the
direct native path without a frame. At `E7C40` the proved dry entrance component
is the portal source. The native registration in `F4630` chooses the portal.
Only the selected record ID and serial, matching path buffer and matching
entrance may consume the retained first leg. Re-audit that sequence and the
continuation from the ladder to the building before porting it to a new DLL.

### Patrol split of excluded members (GRP-01/GRP-04, 2026-12-12)

Owner: `src/UnitCommands/Runtime/PatrolMemberSplit.cs`, `PatrolOrderTransfer.cs`, called from
`BeginManualGroupAdmission` before `Publish`. Reference SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. No new hook, no code
patch and no new native call target: tribes are created and filled only through the Extender
wrappers `Create` (119C00), `UnassignUnit` (123EA0) and `AssignUnit` (11D370).

Trigger: the player frame of the 196100 wrapper (Chore-17 consumer 10AE0, or the fast
scheduler's own dispatch, which already calls 119C00 there) with `newOrder != 0` and patrol
1 (loop) or -1 (first Shift waypoint). Never from 11A980 legs (`11B520(point, 0, 0, 0)`).
119C00 must not run inside 117520 or 1261F0: both loop over the global tribe cursor
`1809302B0`, which 119C00 and 11D1B0 reset. Chore execution (1F7E0) precedes the
simulation step CDE60. 119C00 searches upwards from slot 1 for `+0x40 == 0`. It is not
reservation-safe against a pending local selection slot from 11D1B0 (+0x2A, top-down lanes).
Vanilla's own callers share this limitation.

Raw tribe record = tribe manager (7CC6720) + id * 0x688. The Extender's `GameTribe*` must
equal record + 0x2A; the split checks this for both tribes and stays inactive otherwise.

Copied order fields, mirroring 11DB40 with one source tribe:
- `+0x63A` (2), `+0x63C` (2), `+0x640` (4), `+0x644` (4), `+0x630` (4): attack follow-up;
- `+0x5DC` (2): waypoint index; `+0x5DE` (2): waypoint count; `+0x582` (2): patrol mode;
- `+0x634` (2): stance; `+0x42` (2): role; `+0x50` (2);
- `+0x5B4..+0x5DB`: ten waypoints as x/y words.

Not copied, as in 191250: the 51-update counter `+0x56` and the fast flag `+0x56C`.

Statistics are written after the assignment, mirroring 11D510:
- `+0x5E` = `+0x5C`.
- With members:
  - `+0x48/+0x4A/+0x4C` = leader unit `+0x90C`; `+0x4E` = leader unit `+0x914`.
  - `+0x576/+0x578` = minimum of unit `+0x9A4`, starting at 100. `+0x57A` = maximum, starting at 0.
  - `+0x586` = sum of unit `+0x92C` divided by the count.
  - `+0x57C` (dword), `+0x580`, `+0x584`, `+0x588` = 0.

Unit fields, as public offsets (raw - 0x65C):
- `r_CurrentSpeed` 0x348, `r_CurrentHealthPercentage` 0x2D0, `r_MovementDirection` 0x2B0, `N000000AA` 0x2B8;
- `r_UnitSelected` 0xAE (in the MP checksum) and `GameUnitManager.r_SelectedChimpsCount` at +0x24.

The deselection mirrors the individual branch of 19A5D0 (SURRENDER_SELECTION.md).

Member order: removal by descending unit id (a removed leader is re-elected by 11A2B0 at most
once), then assignment by ascending unit id like 11D510 (first assignment = leader). 123EA0
nulls unit `+0x92E` (dword with the tribe id) of a member of that tribe. 11D370 sets the
leader only when it is 0. Neither touches the unit's route.

Update check: re-audit 11DB40, 11D510, 11B150, 191250, 119C00, 11D370, 123EA0, 11A2B0,
11A980/1178D0/188340 and 19A5D0. Check the tribe record size and the +0x2A Extender base.
There is no pattern fallback: these are structure offsets without a second independent anchor,
so the split stays hash-bound like the enclosing runtime.

### Slotless ladders (integrated 12.12.2026, `src/UnitCommands/Ladders`)

Owner: `SlotlessLadderCandidate`, `NativeLadderHooks`, `NativeLadderBridge`; APIShared owns the stock ladder placement and climb-tick entries and exposes the checked `LadderGeometry` reader; reference hash `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, hash-bound without pattern fallback (bridge stubs replicate stack frames and live registers of the audited bodies; no second evidence exists for a changed image). Failure: Error `SLOTLESS_LADDERS_INACTIVE` with a timestamp, only this feature stays Vanilla (native ladder portals), the multiplayer admission `slotless-ladder-v5` then reports not ready.

| RVA | Use |
|---|---|
| `0x1950B0` (6 bytes) | Placement detour (AuditedEntryDetour, Indirect); private placement via bridge into `0x1950FD` |
| `0x19AB10` (10 bytes) | Climb tick detour; bridge continues at `0x19AB4A` |
| `0x185691` (14 bytes) | Arrival inline hook; continuations `0x1856AE` (stock) / `0x1856B8` (private climb) |
| `0x188355` (19 bytes) | Building-attack completion inline hook; continuations `0x188368`, `0x188384`, `0x18838A` |
| `0xCF400` (7 bytes) | AI siege keep-access detour |
| `0x3B450` (6 bytes) | AI siege assault detour |
| `0x30620` (6 bytes) | Outpost tribe update (manager, tribe id), scope for failed leader queries only. Verify caller 30B61, non-overlap with 30675, E2610 calls 3E6A9 (10 bytes), DA1F9 and DA47C (9 each), mode 0 and component order. |
| `0x19895C`, `0x3C7B1`, `0x3C805`, `0x3C839`, `0x18569F` | Observed continuation spans (hash-pinned, NativeSiteRegistry Observe) |
| `0x8E872`, `0x8E8EF`, `0x8F1C4` | Move cursor dispatcher query returns (PCL broker `slotless-ladder-move-cursor`) |
| `0x8D71D`, `0x8D54E`, `0x8EC064`, `0x8EEF90` | Unit-attack cursor query return, picker arguments, picked count/IDs |
| `0x18E859` (18 bytes) | Spearman ladder defence inline hook in the ladder search `0x18E760` (`SlotlessLadderDefense.cs`): `MOVSX R8D,[RBX+RSI+8EA]`, `MOV EDX,ECX`, `LEA RCX,[0x60AD660]`. Portal id != 0 or a non-slotless answer: re-emitted instructions and the stock call at `0x18E86B` (`0xE2C60`, only caller `0x18E760`). Slotless ladderman accepted: continue at `0x18E870` (`TEST EAX,EAX`) with EAX = 1. Live registers R14 = ladderman id, ECX = spearman component, RSI unit manager, RBX = id * 0x490. No direct edge targets the span interior (byte-wise rel8/rel32 scan of the executable section, 12.12.2026). Observe span `0x18E86B` (13 bytes, call + test + jz). Offline: `tests/LadderDefense.Tests` executes the generated stub on the copied bytes |
| `0x11B75A` | Return of the group leader's `0xE2610` call at `0x11B755` inside `0x11B520` (PCL broker `slotless-ladder-group-move`, `SlotlessLadderGroupMove.cs`). Answer only for original result 0 and mode != 0: target PCL with path manager `+0xC0 = 0`, so `0xDF720` at `0x11B7C7` returns its sentinel 200 at `0xDF75D` without writes. Depends on: `0x11B520` reads `+0x2C` (player), leader `+0x5A`, and consumes the E2610 result only as zero/nonzero plus the DF720 argument (audited 12.12.2026) |
| `0xDC900` (0x45C bytes), `0xDCAC0` | Ladder place search of the order AttachLadderToWall and the return of its `0xE2610` call (PCL broker `slotless-ladder-placement`, `SlotlessLadderPlacement.cs`). The body is SHA-256 pinned and called once before the order. Depends on: result triples from path manager `+0x1B344` (place, wall, unused) with places at a wall first, a flood depth of at most 10, and a result that is tested for zero only (audited 24.12.2026). `0x11E960` case `0x18` passes the leader's current PCL and player. It writes the place to unit `+0x934`/`+0x936` and state `0x67` before `0x196280`; `SlotlessLadderRuntime` reads both to keep the order across a ladder. Case `0x18` calls `0x123090` right after the search; for places behind ladders the existing detour keeps the list itself, because `0x123090` drops places without a ground route. For human players with improved manual commands `OrderLadderPlaces` then sorts the remaining list by the distance to the ordered wall tile; depends on case `0x18` dealing out the list in order and reading only place and wall (25.12.2026). The distance is that of the wall the ladder will lean on (`LeaningWall`), not of the listed one: `0xDC900` lists the first wall in the order E, W, S, N (table `0x3123B0`), but `0x6A560` leans the ladder on the first tile with `(flags & 0x400102) == 0x100` in the order N, S, E, W, NE, NW, SE, SW (table `0x2D4D40`; 30.12.2026) |

Route graph (WEG-05, 12.12.2026): no new RVA. The landing replan relies on the audited call `0x196280(+0x744, +0x746, 0)` at `0x19B156` inside the hooked climb tick `0x19AB10` (after `0x187110` committed the exit tile as Current; [PORTAL_TABLE.md](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/PORTAL_TABLE.md#state-when-the-post-climb-replan-starts-confirmed)); the Extender reports it as `UnitMoveHere`. A changed image must re-audit that the climb tick still replans to `+0x744` from the landing tile, otherwise ladder chains end at the landing tile.

A changed image must re-audit, besides the RVAs above: `0x18E760`'s loop registers (R14/ECX/RSI/RBX) and that `0xE2C60` still compares only state, enabled and region A/B; that `0xD7D50` still validates global id, state 3 and the death marker `+0x8F8` (typed `r_IsKilledByProjectile`, checked by `Marshal.OffsetOf` at installation together with `r_GlobalId`, `r_AIState`, `r_MovementDirection`); that `0x11B520`'s leader query is still followed only by `0xDF720` and that `0xDF720` still returns 200 for `+0xC0 == 0`. No risk-free pattern fallback: the answers depend on register liveness and record semantics that a signature cannot prove.

The machine contract, offline checks and in-game evidence are in [Testmods/SlotlessLadder/UpdateToNewDLL.md](../Testmods/SlotlessLadder/UpdateToNewDLL.md) and [AUDIT.md](../Testmods/SlotlessLadder/AUDIT.md). The hooks are published once in Pathfinding's LibraryLoaded handler (StartupPatchWindow), never during a match.

#### Native ladder conversion at load (2026-12-13, `SlotlessLadderConversion.cs`)

Conversion runs when starting a match or restoring a save. Editor map restore preserves existing native portals and still restores any existing slotless-ladder save data.

No code RVA. Data contract, hash-bound with the slotless ladder hooks (no session exists without them): portal records through `GamePathingManagerAPI.GetPathConnectionRecords` (0x204 bytes each, zeroed like `0xDE090`) and the ladderman's own record id at typed `GameUnit +0x28E` (raw `+0x8EA`: written by `0xD8510`, cleared by `0x195110`, read by `0x18E760`). Update check: the three functions still use raw `+0x8EA` (stride 0x490), `0xDE090` still zeroes 0x204 bytes, and `0xF4540` still skips state 0. No pattern fallback: the field offset has no independent second anchor in a validated span. Evidence: `_inspect/.../PORTAL_TABLE.md` (2026-12-13).

#### Editor portal reservation and capacity

`SlotlessLadderBorrowedPortals.cs` uses the existing entry bridge with the real type-1 record in the editor. The reference DLL is the same as for the bridge. `0xF4630(pathManager, portalId, unitId)` first requires the macro-search portal flag (+0xC0), rejects inactive or full records, increments the count and writes one empty slot in the 50 ID/global-ID pairs. The serial is written at unit raw +0x8F0. The ordinary caller `0x196280` already assigned the record ID at raw +0x8EC and `0xDF720` already chose the direction at +0x8F4. The editor avoids modifying the macro-search scratch. At the verified entry position under the simulation monitor, it reserves those same typed fields and calls the existing `0x1988F0` bridge with the real record. The registration rolls back if entry fails. `0xF4760` owns ordinary expiry and `0x19AB10` owns native completion. Recheck these writes, direction, ID/serial checks, the 50 slot layout and expiry before updating the DLL.

The running match's slotless save record uses the existing actor byte values 0 (reserved) and 1 (climbing), and adds 2 (waiting). Waiters are written in admission order. Saves without waiting actors may retain record version 1. The multiplayer admission ID distinguishes the changed simulation contract.

For a normal player Move onto a wall through a private or borrowed native ladder, the existing target-component slot flood is consumed before assigning overflow. A dry admitted ascent whose exit is in that component supplies a proved path to the ladder foot. A second bounded flood checks each directed ground edge against live routing rules. A replacement foot destination uses the entry witnessed by the route graph, even if the group balances actual ascents across several ladders. If APIShared tile rules are active, the ordinary ground command can fall back to a native builder that does not honor them, so the allocator keeps upper-wall placement. Groups with exact Assassin or moat route receipts retain their normal upper allocation because an unsuitable slot can advance the shared cursor without filling it. Foot-side placements use the directed dry flood without a tile-distance filter around the ladder or the wall. Foot-side orders use the ordinary `196280` call with their own markers and leave ladder reservations untouched. Interior targets still use their full ladder routes. Friendly completed moat targets also use the existing per-member path and common mover. Their candidate placement uses audited directed wet and dry tile edges. The simulation refreshes portal access before each group or dry ladder-foot flood, independently of local cursor history. Assassins with a proved approach share directed deck reachability for the current placement only. Unproved slots still require individual validation. The simulation agreement is `slotless-ladder-v17` (ladder places sorted by the wall of `0x6A560`, unchanged save schema). Manual melee orders distinguish native contact and approach-only entries (DBC60, DA020). Unit replacements use the native movement-only continuation at 0x11EFE1, building approaches use a zero footprint. The unused flood tail is not a list of candidates.

The existing `181890` / `F03C0` recovery hooks retain the native result for ordinary unstacking. For a live ladder-capable unit on dry ground with a marker on the same dry component, the matching `F03C0` call in `181890` identifies collision recovery. Its early skip uses the same tile occupant ID comparison as `181890`, without requiring the ID in the executing-unit scratch or resolving an occupying actor. `F03C0` floods by building-layer membership and placement flags, so a candidate can also be dry ground in a different pathing component. From a component with an eligible private or borrowed ladder ascent, an off-component or non-dry recovery destination is replaced by a free, directed-reachable ground tile in the original component. The original ground result is kept when already on that component. Only the audited `F03C0` result triple changes.

### Synchronized march after partial Move admission (TRP-01, 2026-12-13)

In the FBCB9319 image, the player's Move handler at `0x196100` copies input bit 7 to the tribe's free-unit-speed field at native `+0x56C`. The group mover at `0x11B520` and its common dispatch at `0x118E00` can leave individual orders in place. The movement update at `0x19B260` applies the tribe delay from native `+0x578` on synchronized movement ticks, with the unit's own delay as a lower bound. Greater delay means slower movement.

The existing command Post uses the common dispatch's executed rejection, native skip and individual Move result to determine the participating members. For a group of one carrier type at its ordinary pace, the correction applies to the tribe delay and keeps its native movement animation and running bonus. This behavior reuses the existing hash-bound movement and command hooks.

The simulation runs tribe maintenance `0x117520` after the unit update. When the live tribe ID and native map tick have the same low five bits, its `0x11A700` branch resets native tribe `+0x578` to the leader's base delay and raises it to the maximum delay among valid living members, including members whose Move was rejected. Selection and tribe-role checks occur after this call. This is separate from the initialization of a fresh selection by `0x191250` → `0x11D510`, which also writes the paired `+0x576` statistic.

For partially admitted orders, the flat, group-eligible branch in `0x19B260` is intercepted at `0x19B4DD` for exactly 20 bytes (CMP free-unit-speed flag, JNE to `0x19B506`, MOVZX tribe delay). The per-unit row is keyed by the native current unit slot and checks the unit global ID at `+0x6F0` and tribe global ID at `+0x93C`. A matching unit gets the greater of its native base delay and its accepted-order delay. It follows the original synchronized path from `0x19B506` with marker `+0xA64` set. A missing row replays the original three instructions. This handles the fresh selection's minimum delay and tick maintenance's maximum without changing either shared field. Elevation changes enter `0x19B506` by another branch, and the early special-state jump to `0x19B4FF` lands beyond the new span. The troop-state dispatcher reads the same per-unit row for walking or running cadence.

The live span is checked on the audited hash before publication. Accepted Move callbacks publish the recipients, and vetoed Move callbacks leave prior records in place. Save format v4 and resync schema 5 carry individual recipients and pace. Older records preserve compatible ordinary cadence. Legacy partial records restore native cadence without a per-unit delay because their recipient identity was never written. Recheck all branches into the span, the manager-relative unit identity, current unit slot, and original replay when changing the native DLL.

A fully admitted march with mixed effective delays from an APIShared unit variant also records each recipient's pace. This keeps the effective pace when `0x11A700` refreshes the group delay from the carriers' base delays.

The synchronized selection Chore 16 enters `0x191250` with unit manager, player, and reserved tribe. The audited 10-byte prologue saves RBX and RBP. The native `0x11B150` source-record copy sets manager `+0x736B14` to 1 and stores the source in slot 0. Vanilla removes the old memberships, creates the reserved tribe, assigns the selected units and copies the surviving order in `0x11DB40`. It omits the native free-speed word at raw tribe `+0x56C`. The selection boundary preserves that word for a live march and rebinds accepted per-unit pace to the new generation when the native source was retained. It uses neither the local selection pointer nor local input as multiplayer authority.

### Mounted stockpile movement: probe endpoint exception (TRP-02, 2026-12-12, `src/TroopMovement/MountedStockpileMovementPatch.cs`)

Reference hash `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Hash-bound
like the other three hooks of this feature (constructor requires the audited layout); no
pattern fallback, because the register contract (R15/RBX/RBP/RSI/R12/RCX/EAX) and the table
addresses below are only proven for this image.

| Item | RVA | Contract |
| --- | --- | --- |
| Probe register setup and gate | `0x18E206..0x18E30E` | Exact bytes (`ProbeEndpointWallGatePattern`); resolution must return the reference RVA, otherwise fail-closed. |
| Context hook span | `0x18E2FE`, 16 bytes | `45 85 E4 75 0B A9 00 01 00 10 0F 85 5A 01 00 00`; `DisplacedByteCount` must be 16 after commit. |
| Inner JNE rel8 | `0x18E301` -> `0x18E30E` | Targets the span end (not interior); relocated by RedBird/Iced, executed offline in `tests/Movement.Tests` (`MountedStockpileProbeGateTests`). |
| Rejection JNE rel32 | `0x18E308` -> `0x18E468` | Return -1. |
| DCD60 rule R anchor | `0xDCDC0`, 71 bytes | Building layer `0x4B6AA50` (word), type word `0x64CCCDE + ID * 0x32C`, whitelist `0x2E68D0 + type * 4`. |

Callback: only when the logical switch is on, R12D == 0, EAX has `0x2` and `0x10000100`, RCX is
the tile of RBP/RSI with the same live flags, the target is available, rule R allows the tile,
and R15 is a live Knight/Arab Horseman/Camel Lancer/Heavy Camel whose GameUnit is RBX + 0x65C:
RAX = 0 (EAX is dead after the displaced JNE). Failure keeps Vanilla (error logged once).
Published through `NativePatchGuard.Commit` with the other hooks (foreign-overlap check, later
re-check). Update checks: re-audit `0x18E1E0` registers and branch targets, the span bytes,
EAX liveness after `0x18E308`, `DCD60` predicate and the RedBird replay test.

### Diagonal siege-tower docking (2026-12-19, `src/UnitCommands/Siege/`)

Option `EnableDiagonalSiegeTowerDocking` (host, default off). Hash-bound to FBCB9319: on another hash
the feature stays Vanilla (logged as error). Real multiplayer needs SimulationAgreement
`diagonal-siege-tower-docking` on every peer; docking also needs the deck to be installed.

- `0x181E30` dock spot check (`int(unitManager, unitId, wallTile)`): Indirect detour, displaces
  `48 89 5C 24 08 55` (6 bytes, full prologue checked: `48895C2408 55 56 57 4154 4155 4156 4157
  4883EC40`); no branch into `0x181E31..0x181E35`. Calls the original first; only on 0 tests the
  four diagonal candidates with Vanilla's rules (footprint tables `0x336950/998/9E0/A28`, mask
  `0x4A5014B1`, building type `0x43` exception, active byte `0x3A11EA4`, reachability `0xE2610`
  with regions `0x50EC690`, distance `0x79C0`). Globals: row table `0x402FF2C`, tile row
  `0x3AAE2A4`, unit rows `+0x6EE/+0x72C` (stride `0x490`), building type `0x64CCCDE + id*0x32C`.
  APIShared's neighbouring hook `0x181E00/19` ends before the `CC` padding.
- Deck placement: SE `OnBuildStructure` Post for `MAPPER_SIEGE_TOWER_BASE` (`0x6D580`, building at
  dock-1). Writes TileManager `0x405EDB0` layers `+0x898400` (`0x10000000`), `+0xB0BCA0`,
  `+0xD7E5A0`, `+0xBA86E0`, `+0xA20D40` = 2, then calls `0xD90D0` and `0x5B020` per deck tile
  (prologues checked). Wall target of the tower: unit `+0xA40/+0xA42`.
- Deck edges: APIShared owns `0xD90D0`; Pathfinding registers
  `TileRefreshBroker.TryRegisterEdgeAdjustment` (needs the APIShared version with that API) and
  corrects after the existing `0xDAA50` detour. Direction bytes `module+0x51890D0`, bit `1<<dir`.
- `0x62F60` tower footprint removal (single caller `0x6219D` in `0x61FC0`, type `0x45` only):
  Indirect detour, displaces `48 89 5C 24 08 48 89 6C 24 10` (10 bytes). Collects deck tiles by
  building id before the original and repeats the per-tile clears of `0x62F60/0x628F0` (incl.
  unit chain `+0xBF6C00`, `+0x8FA`, `+0x6C0`, `+0xA5A`) afterwards.

Update checks: re-audit `0x181E30` (candidates, tables, masks, distance) and its six callers,
`0x6D580` placement offset, `0x76D40`/`0x725E0` footprint writes, `0xD86F0` dock edges, the
`0x61FC0 -> 0x62F60 -> 0x628F0` removal chain, the deploy frame table `0x32E970`, and the
layouts above. Facts: baseline `knowledge/CRENELATED_WALLS.md`, section on siege-tower docking.
- AI targets: APIShared `AiGlobalTaskEvents.TryRegisterAdjustment` (APIShared 0.100.3) after `0x10DF60` appends
  rows to the per-attacker siege table (`0x2EBAA00/0x2EBA9FC/0x2EBAA08 + p*0x177BC`, 16-byte rows, capacity
  1000) for diagonal wall tiles, with Vanilla's row predicates (camp region `0x2E97D10`, distance raster
  `0x5759230`, plan bits `0x53AD4B0`, exclusion list `0x2E93E8C/0x2E97D0C`, owner/height layers `0x4E79D90`,
  `0x4DDD350`, `0x4E2B870`) and calls `0xE7530` (entry `40 53 55 56 57 48 83 EC 28`) for spacing. Update checks:
  the tower block `0x10E9CD..0x10EC3B`, consumers `0x111F20`/`0x122B40` case 0x414 and these layouts.

### Siege paths through ladders on maps with obstructed keeps

CF360 and CF400 read the door tile of each keep at player resource offset 0x1E0 (manager displacement 0x12EDA0). The keep origin at 0xA0 can have component zero while the entrance has a valid component. Preserve the native direction from defender door to attacker door. Verify with MP-ladder-ai-siege and MP-ladder-ai-post.
