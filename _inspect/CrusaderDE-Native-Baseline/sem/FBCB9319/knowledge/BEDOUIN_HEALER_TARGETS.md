# Bedouin healer target selection [Scope: Vanilla]

Native build: `CrusaderDE.dll` SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, image base `0x180000000`. Static findings below use the semantic decompiler and entry disassembly. Function names remain `candidate` until live confirmation.

- `FUN_1800d1ad0` (RVA `0xD1AD0`) periodically calls `FUN_180181340` with the unit-manager pointer in RCX and player ID 0–8 in EDX. Both direct call sites target the function entry at RVA `0x181340`.
- `FUN_180181340` (RVA `0x181340`) rebuilds each player's unit-ID (`short[10000]`) and global-ID (`int[10000]`) candidate arrays. It scans game IDs 1 through `r_NextUnitId - 1`, requires `AliveState == 2`, native field `GameUnit + 0x29C == 0`, same alliance and nonzero native field `GameUnit + 0x2A0`. Eight type IDs are explicitly skipped: 39/40/41 (Catapult/Trebuchet/Mangonel), 58/59/60/61 (Siege Tower/Ram/Portable Shield/Ballista), and 77 (Arab Ballista). The active list also depends on the native player-owner field at `GameUnit + 0x92` and an alternate game flag. The exact civilian exclusion among these gates is not yet individually proven.
- `FUN_18018de10` (RVA `0x18DE10`) is called only by the Bedouin healer updater `FUN_180174100` (RVA `0x174100`). It reads the above candidate arrays, checks self, injury, `+0x29C`, `+0x458`, matching global ID, range, height and line of sight. It returns an in-range unit ID; for a more distant selected target it orders movement with `FUN_180196280` and changes the healer to state `0x65`, returning zero.
- The healer updater reads and writes its AI state at `GameUnit + 0x2BC` and its current target's one-based unit ID at `GameUnit + 0x450`. The selector uses world positions at `GameUnit + 0xB2/+0xB4`; its ordinary search threshold begins at `0x20` world units. These fields support read-only per-catapult diagnostics, but list inclusion alone does not establish that the selector accepted a target.
- The healer updater's state 7 verifies target ID/global ID, injury and `+0x29C`; it searches again when invalid. On a healing pulse it adds 10 HP, clamps to maximum and updates percentage and health-bar blocks. It also retargets after a unit reaches maximum HP. `FUN_180188340` checks movement completion and `FUN_180197a10` turns the healer toward the target.
- The Script Extender 2.12.0 `OnUnitHealByBedouinHealer` hook changes the later heal amount; it does not change target selection. Fixes has separate Bedouin-healer creation patches, not a detour at the list-builder entry.

Machine entry contract: RVA `0x181340` begins `48 89 5C 24 10 48 89 6C 24 20`; the installed RedBird NativeX64 backend 1.5.0 copied-entry probe selected `Indirect`, displaced exactly 10 bytes, installed `FF 25` with a valid pointer slot and hook entry, then restored all copied bytes.

## Healing effect boundary (FBCB9319)

The 174100 updater loads the current context slot at 17411C and the unit
manager at 174123. In state 7, 174769 reads target slot +AAC. Validate
+AB0 against +6F0 of the target, injury at +A20/+A24 and death flag +8F8.
1748AE checks target contact byte +AB4. An invalid target leads to 18DE10
and 1748E0 updates the slot on success. Both routes meet at 174912 with
R9 = target slot * 490. 17491A adds ten, 17491D marks the contact, 174928
stores HP and 174932 compares signed against maximum. A full heal restores
the maximum at 174938 and invokes selection again. 1749C7 computes the
percentage and blocks on partial heal. All offsets are hex relative to the
indexed unit manager, not to the start of GameUnit.

The installed Extender replaces the ADD via BulkUnitDetours, reading the
configured patient-type value and raising OnUnitHealByBedouinHealer Pre.
The mutable Heal value enters the original sum. No additional event should
write HP or alter the contact byte. The amount is not a target selector.

## Concurrent contacts (FBCB9319)

182B00 starts the first unit pass with slot 1 and clears the low byte at
manager + slot * 490h + AB4h (182D18) for every occupied slot before the
later AI dispatch pass. This is GameUnit + 458h, not the adjacent shield
field. The initialization at 17FEF0 also clears this byte.

18DE10 excludes marked patients during acquisition. In 174100, keeping a
target requires a clear byte at 1748AE. Otherwise the healer searches again.
A newly acquired target may already be reserved during a state change.
17491D marks the patient independently of the amount from the Extender
event at 17491A. A zero pulse therefore consumes contact. After a full heal,
the healer can reserve another target without applying a second amount.
Do not infer a pulse from a reservation or from changing HP alone.

The ordinary HP initializers at 197EF0, 19A240 and 19C300 set both current
and maximum HP independently of this path. The Extender SetCurrentHealth
and the Tweaker ApothecaryHealing direct write bypass 17491A. Their amounts
do not establish a Bedouin healer identity. Keep their attribution separate.
EffectAcceptance.healing checks one blocked patient, two simultaneous
patients and direct writes by observing the event and the actual HP delta.
