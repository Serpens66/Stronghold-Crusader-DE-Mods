# Stationary guards and ox demand

Applies only to CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Verify against [CURRENT](../../../CURRENT.md) and the installed image first. Addresses are RVAs.

## Quarry decision

The call at `53B57` passes the player in EDX to `2DD30`. A nonzero EAX enables the placement attempt at `53B65` (`50F90`). That path reads the selected quarry from the player block. It still checks placement prerequisites. A positive decision alone does not demonstrate construction.

* `2DD4C` saves the player in RBP. The check at `2DD83` rejects ten or more ox bases. That exit precedes the reset of the selected ID. Never interpret a nonzero ID alone as a request.
* The loop starting at `2DDB0` uses the linked pile and checks three quarry slots against the reverse assignments. It can stop at an unserved quarry, so later slots may not have been cleaned. At `2DEA1` the integer quotient is waiting stone divided by assigned bases. Only a strictly better quotient replaces the candidate. At `2DECC` the winning quotient must exceed 20.
* Both successful exits and the zero return join at `2DEE4` before restoring RBX (`48 8B 5C 24 50`). RBP is restored at `2DEE9` and RSI at `2DEEE`. At entry to this sequence RSI points to the selected ID after the cap check (`379D8A4 + player * 583C`, hexadecimal). RedBird used a 14-byte jump in the live test, covering three instructions (15 bytes). Validate all 15 bytes and run the callback **before** replaying the restores. Reading the player after replay failed the native 20-block long-distance test. When adjusting the decision keep EAX and GamePlayerResources.r_AIQuarryNeedingOxTetherId consistent.

## Counting delivered stone

The quarry ox storage branch checks the destination at `132DD6` and available storage at `132E09`. Failure diverts to `132EC9`. The branch calls `B6100` at `132E4B` before the Extender observation point `132E57` (current unit ID in RAX). The following instructions decrement the carrier amount by one (`132E6E`) and increment the player counter (`132E77`). The Extender labels this event `OnQuarryOxDropOffStone` with phase Pre. Count one per event after filtering by player and ox type. It measures gross drop-offs, not net changes in stock after other consumers and trade.

## Guard storage

The allocator at `2BC40` called from `292BB` resolves storage by class (base table `2CEE80`, corresponding unit types at `2CEE00`). Stationary dispatch at `3D9E0` checks the stored group and global identity. The handler at `3E850` scans ten tiles and decrements the ordinal only on nonzero entries (`3E8A8–3E8BF`). A gap in raw tiles does not imply a gap in storage. The subsequent path checks `3E650` before dispatching to `11DD10` or falling back to `3E940`. Never treat moving patrols as stationary orders.

Arab swordsmen start at 160. Ordinals 4–7 overlap roles 164–167, including harassment engineers, economy protection and bodyguards. This does not justify dropping ordinals 8 and 9 or skipping those slots for every other class. Expanded guarding spots above the native ten belong to the separate Fixes implementation.

## Returning after a siege

In the stationary dispatcher, a positive last-stand phase at `3DA8E` changes the order for ordinary ground guards to the keep (`3DACD → 3E940`). Role 230 follows normal dispatch. A leader on a tile matching mask `0x10000100` skips this diversion. Once the phase expires the ordinary route at `3DADD` applies again. In paired run `paired-4a1870ccbce1` all 14 ground guards left their posts and returned without a mod move order. Losing a tower alone is not evidence that the surviving guards lost their assignments.

In the group move path at `11DDF3`, `79C0` writes max(abs(dx),abs(dy)) at output +12. The comparison at `11DDF8` excludes a member at distance <= 4 via the mark at `11DE0D`. This is a per-member exclusion, not proof of an unreachable destination. The individual dispatch sets state `0x65` at `11BF8B` and tests the result of `196280` at `11C05C`.
