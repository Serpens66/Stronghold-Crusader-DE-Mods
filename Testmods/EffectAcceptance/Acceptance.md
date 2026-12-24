# Runtime effect acceptance

Run these scenarios from the mods workspace using Tests.ps1. The test plugin
is inert unless the runner has supplied the scenario and run ID. Use the
verified APIShared workspace package and an isolated layout with 000shcdese.
The runner supplies the test plugin. Do not copy test plugins permanently to the game.

```powershell
.\Tests.ps1 doctor -Json
.\Tests.ps1 build -Test EffectAcceptance.effects
.\Tests.ps1 run -Test EffectAcceptance.effects -PluginLayout $layout -DryRun
.\Tests.ps1 run -Test EffectAcceptance.effects -PluginLayout $layout
```

Substitute the scenario suffix below. Check the runner result, restoration
status and the archived LogOutput.log. All ordinary scenarios use the local
two-player test AI.map. The editor needs the editable version in the user Maps
directory. Tests expect vanilla HP, tables and starting settings. The native
calls are bound to the exact game hash in Combat.cs.

| Suffix | Checks |
| --- | --- |
| effects | Saves an active effect and reloads in a new session. Exercises buildings, group membership after spawn, ownership, stacking, projectile launch factors, shield loss, fire and two lethal rescues. The temporary owner and fear writes are restored under the same simulation lock. |
| absent | Starts a new game process without registering the effects. Loads the previous save and writes a new one. |
| return | Re-registers the effects. Checks notification, opaque state, elapsed time, exactly one confirmation and final removal. |
| editor | Applies and removes a maximum HP factor before leaving the editor without saving the map. |
| trap | Walks units across two real pits. Verifies trap consumption with and without protection. Separately invokes the native collapse calculation on a walkable occupied footprint. |
| area | Fires real projectiles at a well. Compares protected and unprotected area contacts. |
| blaze | Sets a hovel on fire and checks accumulated HP loss against receipts. |
| extreme | Invokes both native volley signatures against adjacent recipients and checks independent factors. |
| tower | Uses test_pathfinding.map with the human at start 2 and the opponent at start 0. Deploys a tower with four engineers at the existing wall. |
| cara | Also include Sultan's Barracks 0.1.0 in the isolated layout. Calls its recruitment mark function, then tests Mamluk and Shield Bearer against an unmarked carrier and an enemy archer. Requires its original configuration. |
| baseline, perf | Compare unregistered and registered damage processing, with median timings for five batches of 64 melee hits. An allocation value of -1 means the runtime counter is unavailable or failed its calibration. |

## Separate-process restore sequence

Build once. Run effects, absent, absent, return, in that order. Before each
of the last three runs copy the single archived SerpAcceptance-*.sav from the
preceding run's evidence directory to
`Testmods/EffectAcceptance/obj/TestPackage/EffectAcceptance_Serp/provider.sav`.
Rebuilding the test package may clear this file. Never use a player save.
Remove only the temporary provider.sav after the sequence.

## Multiplayer

Use MP-effects-host from MultiplayerAcceptance with its paired client and
the isolated layout. The host writes 52 and the client writes 53 into the
provider state. Both HP values must stay doubled through automatic repair.
The client must receive 52, both peers remove the effect, and both must
continue at the original maximum without another repair. Check both peer
summaries and restoration on both computers.
