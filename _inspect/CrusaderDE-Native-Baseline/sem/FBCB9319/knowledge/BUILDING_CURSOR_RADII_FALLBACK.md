# Building cursor radii, measurement points and mode5 fallback [Scope: Vanilla]

Static audit, 2026-12-13. Installed canonical CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT and the selected semantic dataset. Addresses are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed tables, formulas, writes and branches. No game, native function or runtime test was executed.

## Evidence and bounds

Primary Binary Ninja evidence: [building-cursor-radii-fallback-evidence.json](../binja/building-cursor-radii-fallback-evidence.json): twelve bounded raw code/table reads, cursor metadata and successful closure of this task's own unmodified item25. The view did not discover `0x191C90` as a function; the three original `function_not_found` responses remain visible. A separate [complete 130-byte raw helper capture](../binja/cursor-selection-helper-evidence.json), independently matched to the canonical PE and fully decoded, closes that discovery limitation. All raw reads and helper instructions match the PE in [building-cursor-radii-fallback-crosscheck.json](../binja/building-cursor-radii-fallback-crosscheck.json).

This resolves the representative-type radii and `0x8ED3C` tail left incomplete in [MOVE_COMMAND_RELEASE.md](MOVE_COMMAND_RELEASE.md#2026-12-12-move-targets-patrol-advancement-and-mode-5-building-cursor). Existing [UNIT_COMMAND_CURSOR_BOUNDARY.md](UNIT_COMMAND_CURSOR_BOUNDARY.md) already closes the large cursor function's PE boundary and19 embedded jump tables; that full CFG was not rebuilt. The current bounded reads supplement its callee/branch semantics, not a new whole-cursor audit. Existing [PLAYER_ATTACK_COMMAND_TRANSPORT.md](PLAYER_ATTACK_COMMAND_TRANSPORT.md) remains authoritative for the queued command namespace and producer sites.

Scope is the selected native representative and these particular building/ground fallback branches. No assertion is made that every selected member has the same range, that displayed feedback guarantees a successful attack, that all rejected building checks use this fallback, or that later input/release/network admission always succeeds.

## Missing building radii and their actual measurement points

The representative switch at `0x8DD72` uses byte table `0x90154` and DWORD targets `0x9012C`, indexed by type minus22. Let N be signed DWORD raw building `+0x154`; let h=trunc(N/2), computed by CDQ/SUB/SAR. Source vocabulary calls this footprint grid size (public GameBuilding `+0xF8`), not a pixel radius. Symbolic vocabulary is not a new compiled-SDK identity claim.

The common signed Int32 distance calculation at `0x8E065..0x8E0AD` is:

`D = (buildingBeginX + offset - representativeCurrentX)^2 + (buildingBeginY + offset - representativeCurrentY)^2`.

The offset is stack local `+0x4C`, initialized0 at `0x8C660`. Only the listed footprint-dependent branches overwrite it with h. Therefore the older blanket description "building centre" is too broad: fixed-radius representatives below use the building's Begin tile, whereas the footprint-dependent ones use Begin+(h,h).

| Representative type | Radius-producing block | Squared threshold | Measurement offset |
|---:|---|---|---|
|72|`0x8DDE9`|484 =22Â²|0|
|76,81|`0x8DE3B`|(h+11)Â²|h|
|39|`0x8DE87`|(h+75)Â²|h|
|40|`0x8DEA9`|(h+85)Â²|h|
|41|`0x8DECB`|(h+70)Â²|h|
|61|`0x8DEED`|(h+85)Â²|h|
|77|`0x8DF42`|(h+54)Â²|h|

The already documented default ranged threshold in R15D is2916=54Â² (`0x8D34C`); those default branches do not write offset and retain0. All products/comparisons are native32-bit arithmetic; these formulas describe ordinary valid map/building sizes, not arbitrary corrupt values or overflow safety.

The threshold is not the whole admission rule. At `0x8E0AD` signed D>threshold branches to the failure path; equality continues. The pitch-ditch special check and peace/native-mode conditions can replace the threshold with -1 before this comparison. Passing distance still reaches the special-selection helper/damageability checks. No projectile range or eventual firing range is inferred from this cursor calculation.

## Gate/tower overrides remain type dependent

Four additional byte/DWORD pairs are read from the canonical PE:

- Types72 and76/81: all building types `0x2D..0x30` and `0x4A..0x4E` map to `0x8DE22`, setting threshold EBX=-1. Mode5 then follows `0x8DE27 -> 0x8DF92`; the later EBX==-1 test skips the melee approach probe. Other building types keep their own thresholds.
- Types61 and77: those same gate/tower types map directly to `0x8DF36` (EDI=EBX=-1), then the common tail. Other buildings keep the footprint-dependent threshold.
- Types39,40,41 go directly from their formula to the common tail without these gate/tower subtype tables.

These are per-type exceptions, not one universal ranged-building rule. In particular a negative threshold rejects the building-distance leg, but **does not by itself prove final refusal feedback**, because mode5 has the separate fallback below.

## Which failure reaches 0x8ED3C

The forced building-hover branch marks local `+0x58 = 1` at `0x8DC92`. A failed distance test reaches `0x8E130`; only a nonzero local `+0x58` goes to `0x8ED3C`. The unmarked ordinary object path takes `0x8E13B` instead. A failed damageability test also goes directly to `0x8E13B`; this is not a catch-all for every building rejection.

Therefore `0x8ED3C` is a **mode5 distance-failure fallback**, not simply an unconditional refusal exit. It makes a second, different measurement against the raw mouse tile.

## Fallback distance uses raw mouse tile and no footprint offset

At `0x8ED3C` the representative's type selects byte table `0x90424` / DWORD targets `0x90408`. It computes squared distance from representative Current tile to raw mouse X/Y at image `0x3A11E2C/0x3A11E30`, with **no building origin or h offset**.

| Types in this bounded table | Fallback squared threshold |
|---|---|
|22,23,70,74,77,83|Retained R15D=2916=54Â² on the inspected building path|
|72|484=22Â²|
|76,81|121=11Â²|
|39|5625=75Â²|
|40,61|7225=85Â²|
|41|4900=70Â²|
|Other default table cases / outside switch range|0 (passes this comparison only at zero squared distance)|

The default54Â² value originates at `0x8D34C` and is not changed on the inspected building leg before fallback. The branch saves/restores the surrounding R15 input value after comparing. It does not mutate a building record or request a new route to establish this distance.

## In-range fallback is ground-attack feedback

When raw-mouse distance is <= the fallback threshold, `0x8EDF9..0x8EE26` writes:

- QWORD image `0x60AD55C = 9`, hence command DWORD9 **and detail DWORD `0x60AD560 = 0`**;
- QWORD image `0x60AD580 = 0` (the paired unit-target/identity feedback fields);
- file DWORD `0x60AD54C = 107`, image DWORD `0x60AD548 = 32`;
- local dispatch/cursor state R13D=2, then jumps to common `0x8D897`.

This is ground-attack feedback (detail0), not successful building targeting (detail1). The hovered building's own lifetime/attackability is not proved by these writes. The mode5 ground release path at `0x8F75E` checks its state, reads detail at `0x8F768`, and with detail0 reaches the already audited `0x8F78D` ground branch. On an accepted release that branch queues the preliminary Move through `0x195E30` and then opcode36 with payload command5 through `0x199C30` (`0x8F7BA` / `0x8F7E9`). This is conditional on the remaining native input/release predicates; the fallback alone does not queue an order.

Accordingly a forced building leg can fail and leave a legal ground-attack cursor near the raw mouse tile. Describing the intermediate building failure as final refusal loses that separate branch.

## Out-of-range and common special-selection rejection

If raw-mouse distance exceeds the fallback threshold, `0x8EDF3` branches to `0x8E7F5`, which sets detail=-1, local state4, file172, image65, DWORD image `0x60AD550 = 16` and command17, then goes to the same common tail. These are refusal feedback values, not transport opcode17.

The in-range fallback still has one common veto at `0x8D897`: `0x191C90(unitManager)` nonzero together with surrounding local `+0x44 == 0` replaces feedback with the same refusal values. The helper's complete body scans alive, death-marker-zero, selected (`raw +0x68C != 0`) units; it returns0 on a qualifying selected unit of another native-view owner, or returns the ID of an owned selected type55. It also writes the global unit-loop cursor at image `0x9302C4`: initialize1, increment while scanning and leave the visited/final value on return. It is not a side-effect-free predicate or a path/route probe. The exact local flag is retained as a machine predicate rather than assigned a new unproved semantic name.

Thus neither "distance failure always refuses" nor "fallback distance always accepts" is supported. The body provides both a ground-feedback alternative and this later veto. Final input handling and downstream per-member order behavior remain separate contracts; no game, save/load or multiplayer result is added.
