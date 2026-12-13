# Shared path-search state: pair cache, counters and ring outputs [Scope: Vanilla]

Static audit, 2026-12-13. Installed canonical `CrusaderDE.dll` SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches [CURRENT.json](../../../../CURRENT.json) and the selected semantic dataset. Addresses are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed branches, stores and complete bounded bodies. No native execution, gameplay acceptance or mod changes.

## Evidence and bounds

- [Binary Ninja captures](../binja/pathing-lifetimes-evidence.json): complete paginated information, pseudocode and disassembly for `CDE60`, `E2CA0`, `D84A0`, `E49D0`, `C0270`, `DA020`, `E3B90`, `E62F0`, `D9C40`. This view did not discover the small arrival helper `188340` as a function; its complete 77-byte raw memory capture instead matches the canonical PE. Function-discovery absence is not missing code.
- [Canonical PE crosscheck](../binja/pathing-lifetimes-crosscheck.json) and [reproduction source](../binja/pathing_lifetimes_crosscheck.py): hashes, independent Capstone instructions, current indexed direct references, ring counts and raw arrival-byte comparison. A contiguous PE span and a Ghidra body-byte hash remain separately identified where embedded switch data affects function extent.
- Existing bounded contracts: [ENEMY_GATE_ASSASSINS.md](ENEMY_GATE_ASSASSINS.md), [GROUND_ROUTE_BUILDERS.md](GROUND_ROUTE_BUILDERS.md), [ENEMY_BRIDGE_GENERAL_DIAGNOSIS.md](ENEMY_BRIDGE_GENERAL_DIAGNOSIS.md), [UNIT_COMMAND_PROBE_SCRATCH.md](UNIT_COMMAND_PROBE_SCRATCH.md), [PORTAL_PHASE_ORDER.md](PORTAL_PHASE_ORDER.md).

The selected xref index describes discovered direct operands, not all computed aliases. Searches of context offsets must distinguish unrelated objects with the same numeric offset. No universal exclusion of external or computed writes is asserted.

## Assassin pair-cache lifetime

Let `M = 0x60AD660`. `E2CA0(M, sourceTile, targetTile, bypassByte)` reads signed PCL WORDs from both tiles. Equal PCLs return 1 before the unequal-zero rejection and before cache work. For differing nonzero PCLs, bypass zero permits the ten positive pairs at `M+416D8C` and ten negative pairs at `M+416DDC`. Pairs are unordered, keyed by PCL values alone, without player, topology serial, endpoint coordinates or direction-byte version.

At `E2D10` the body tests DWORD `M+90`. When zero, `E2D1C` sets it to 1 and fills all twenty pair slots with `(-1,-1)`. It then performs the uncached `D9C40` call. With an already initialized cache, the body checks positive pairs first, then negative pairs. A hit returns without a tile search. A miss runs the search and inserts the PCL pair into the first free slot of the appropriate table. A full table does not evict an older pair; the current result is returned without insertion. Bypass nonzero skips both lookup/initialization and insertion, but can still run the shared tile search.

The formerly missing ordinary invalidator is **`CDE60` instruction `CE19E`**, bytes `C70548F5FD0500000000`: a DWORD zero store to image RVA `60AD6F0 = M+90`. It occurs in the eligible simulation branch after `109690`, immediately before normal portal refresh `F4540` at `CE1A8`, and before terminal building cleanup, AI/player work and the main unit pass. The enclosing mode/pause/step conditions are those in [PORTAL_PHASE_ORDER.md](PORTAL_PHASE_ORDER.md); this is not every managed render or every call of `DLL_RunTick`.

Clearing the flag does not erase the old pairs immediately. The next eligible non-bypassed unequal/nonzero query initializes them; an equal-PCL or bypassed query need not do so. The ordinary lifetime is reuse between this invalidation and the next eligible invalidation, with lazy initialization. It is not a permanent cache across all simulation passes.

`E49D0`'s complete region-rebuild body does **not** clear `M+90` or those pair arrays. Neither do the audited direction/region dirty helper `E3B90`, path-grid reset `E6250`, or portal-table reset `E62F0`. The complete `D84A0` initializer resets counters, several mode fields, grids and portals, but has no store to `M+90`. Thus none of these particular bodies supplies an immediate cache invalidation contract. The normal `CDE60` store is independent of whether the earlier conditional region rebuild actually rebuilt anything.

A query after a topology/PCL change but before a subsequent eligible flag reset therefore cannot be declared fresh solely because a rebuild happened. Conversely, no stale gameplay result is demonstrated here: that requires the affected pair to have been cached, a relevant change, and another query before invalidation. The static audit identifies the actual boundary rather than inventing a per-mutation invalidation guarantee. Arbitrary load callers, external modifications and calculated alias writers are not universally excluded by this bounded inventory.

## The M+BC counter

`D9C40` increments DWORD `M+BC` at `D9D50`, bytes `FF83BC000000`, after input-coordinate/availability admission and fresh/resumed search setup. Invalid inputs rejected before that point do not increment it. It increments once per admitted invocation, including a resumed invocation; it is not the number of expanded nodes, successful routes, milliseconds, or cache hits. A pair-cache hit does not call `D9C40` and therefore does not increment it through this path.

`D84A0` zeros the counter at `D84CD`, bytes `8981BC000000`. The complete inspected search/cache/region bodies do not branch on this counter. The direct absolute reference index contains no operand targeting `M+BC`; context-relative increment/reset remain visible despite that absence. Text searches also find `+BC` in unrelated render/settings/record-copy contexts; identical offsets alone cannot classify them as path-manager readers.

The bounded result is **no behavioral reader established**, not a universal proof that every possible alias is write-only. Calling this an admitted search-invocation counter is justified; using it as a node-cost measure or as evidence that no other code can ever read it is not. Known reset/increment and the negative-search scope replace the unqualified old `+BC readers` question.

## Building-ring output ownership and domain

`C0270(buildingManager, shape, adjustment, ordinal, expansion)` uses output DWORDs at manager `+31B7D0/+31B7D4`. With canonical building manager `64CCBB0`, these are precisely globals `67E8380/67E8384`; they are not path-manager fields.

For supported shapes 1..13, each switch arm writes X and carries the table Y into the common Y store before either output is read by postprocessing. The default arm starts both outputs at zero. Expansion adjusts one axis according to `(ordinal / shape)*2`; subsequent negative-coordinate correction uses the adjustment argument. A call with shape zero reaches a division by that input, so this is not a universally valid arbitrary-integer helper. The caller must supply its real domain; no new native guard is inferred.

`DA020`'s two enumeration loops both call `C0270(64CCBB0, shape, 1, ordinal, 0)` before using these globals. The first call precedes current-candidate coordinates, height and reachability checks; later contact-coordinate rereads remain in that iteration. The relevant intervening `E2610` and `E2CA0 -> D9C40` bodies do not write these building-manager outputs. Nested search can clobber **search** scratch, but not these two outputs in this bounded chain. The second loop likewise calls the helper before its coordinate checks. This closes the old ring-output write-before-read question for the approach chain.

Canonical count table `2E8FD8`, indices 0..14, contains `0,4,8,...,56`. Later `DA020` rings stop before 14. Its initial ring uses the building's stored shape value, so count-table availability is not proof of a matching shape arm in `C0270`: index14 has count56 but selects the helper's default arm, with zero base offsets when expansion is zero. Shape0 has count0 and avoids the initial helper call in this caller. These are bounded caller/initialized-table facts; they do not prove which outlying shapes normal current building creators can supply.

## Previously open reader inventory and arrival wording

The old note in `UNIT_COMMAND_PROBE_SCRATCH.md` asking for proof for all 89 stamp/distance readers was superseded by the full reader-family inventory already in [GROUND_ROUTE_BUILDERS.md](GROUND_ROUTE_BUILDERS.md#0xf4930-failure-path-and-the-state-of-a-failed-ground-search-audit-30102026). It distinguishes clearers, own-search callers and post-search consumers; ordinary `DA590` continuation is confined to the audited group admission flow. This is not a promise that an inner search preserves an outer one. The concrete nested `DBC60 -> E2CA0` interaction remains a separate ownership question, rather than a reason to repeat all 89 audits.

The arrival summary also needs its existing exception preserved: `188340` returns true for flags zero and **either portal zero or requested XY equal current XY**. Without an active portal it performs no distance/original-goal test. With an active portal it does compare that XY pair. The complete original audit is in [TRAPPED_UNIT_RESCUE_AUDIT.md](TRAPPED_UNIT_RESCUE_AUDIT.md#27112026--ordinary-route-end-and-a-later-independent-idle-phase-vanilla-facts); the new raw-byte check independently confirms the 77-byte body, without reclassifying the prior evidence as a new discovery.
