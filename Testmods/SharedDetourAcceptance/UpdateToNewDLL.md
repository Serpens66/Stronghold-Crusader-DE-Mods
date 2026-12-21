# Shared detour acceptance

## Existing consumer compatibility

Run `Run.ps1 -GameDir <game> -Compatibility` with the full installed plugin set
including BugfixesAndQoL. Optionally supply an external `-PluginLayout`.
The test loads test_dustynoattack2.sav, waits 300 ticks, returns to the main
menu and opens test_assassinkeep.map. In both worlds it expects BugfixesAndQoL
to own the existing crenel entry and no shared detours or site refusals.
It never registers test hooks or invokes the entry in this mode.
Revisit the assertions when production consumers adopt shared detours.

## Isolated shared entry

Run without switches other than GameDir. Only the audited FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2 image is supported.
Both test assemblies use the straight crenel predicate at RVA 0x5C2D0.
Win64 int(tile manager pointer, packed tile, row, direction). Review CRENELATED_WALLS.md
and recheck the complete 237-byte body, the two renderer calls at 0x65DD6 and
0x65E4F, no incoming edges inside the two displaced 5-byte MOVs, direction 0,
row neighbor bounds, result 0/1 and absence of game writes before any update.
The test makes explicit calls under the engine monitor. Normal calls pass through.
Exclude BugfixesAndQoL, whose exclusive site must take priority. No pattern fallback.
On mismatch the test fails without modifying the entry.
