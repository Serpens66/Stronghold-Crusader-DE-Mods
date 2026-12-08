# Wall Abriss Probe native data contract

The test mod registers a managed observer with DesyncTest for native Chore 41.
It adds no native hooks, network handlers, input injection or gameplay mutations.
Its Harmony patches observe the validated managed BugfixesAndQoL methods only.
The installed public Extender views supply the packed tile state and whole stock.

The additional fractional stone refund sample is the signed Int16 at
`CrusaderDE.dll + 0x379CFE8 + playerId * 0x583C` on SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The 1-based player ID is the authenticated command issuer. Disassembly of
`0xC44F0..0xC453B` proves that this is the per-player wall **refund** remainder
in quarters of a stone. The later `0xC45AB` call can add a whole stone to
stock. The building remainder is a distinct address. See [the complete wall
charge and refund audit](../../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/WALL_COSTS_REFUNDS.md).
The probe disables this one sample for a different file hash or out-of-image
field. There is no pattern fallback for the record layout. Retest the branch
and data target against the new native DLL before updating the contract.

Simulation records only contain snapshots and transfer to the Unity context
for logging. `WALL_ABRISS_READY`, `WALL_ABRISS_MISSION` and
`WALL_ABRISS_FIRST_TICK` confirm startup and process-lived callbacks.
`WALL_ABRISS_GESTURE` is local context. Match
`WALL_ABRISS_COMMAND` and `WALL_ABRISS_TILE` by mission, opcode, tick, player,
command, tile and stage. Raw display bits and local frame numbers are
context; a difference in those values alone is not a desync.

The follow-up combat trace uses the public Script Extender events for melee
and projectile damage (before and after the original call), projectile hits,
fire damage, and melee/projectile death branches. The last three observations
are pre-phase only. Wrapper events omit Post when a subscriber skips the
original, and the proposed damage is not a substitute for the HP change.
The low word exposed as `r_IsKilledByProjectile` is the death marker for
melee and projectile deaths. See the [complete life audit](../../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/GATEHOUSE_LIVING_CAPTURE.md).

`WALL_ABRISS_COMBAT_FOCUS` lists the observed one-based slots for this
experiment. Entries include global identities so recycled slots can be
distinguished. `targetState` and `attackerState` list global ID, type,
controller, current HP, max HP, alive state, death marker, AI state, tile X,
and tile Y. `projectileState` lists global ID, type, and the raw source-player
field. The probe does not retain event arguments, pointers or UI state.
