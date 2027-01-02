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
| market | Load per-player wood discounts over fixed market lots. Check goods report refresh, insufficient funds, normal and large manual trades, automatic thresholds with a temporary post ID gate, AI quotes, ally valuation and removal. |
| foundations | Save and reload a two-member transaction with attacker and output category filters. Inspect live HP before and after projection, test rollback, a real yield wrapper and removal. |
| prices | Include UnitCosts and BugfixesAndQoL with AI procurement active. The prices case omits unrelated fire and projectile hooks. Verify the AI variant after reload with a 50% cloth discount and an offer of five gold per unit, including a non-spending dry run. Before launch set the Slinger to 16, human adjustment âˆ’4, variant to 20 with human adjustment +4 and Archer to 14 without weapons plus 6 for humans. Compare human and AI quotes (AI Slinger 19), save a 1.5 variant factor and a 0.5 cloth factor, reload, check European dry runs, legacy and native extras, buy and mark the variant for 36 and use the ordinary discounted Slinger path for 6. Check a cloth balance of 12, 8 and 6 across both purchases. |
| values | Saves and reloads the four live scalars and fire resistance. Restores a deliberately divergent quote via the strict effect resync participant locally (no transport). Checks a unit delay, recruitment quote, building selector, fire calculation, actual calendar income from seeded history and removal. Calls the installed worker yield wrapper with a temporary home link. Checks insufficient funds and a dry run at the mercenary entry. Sends an ordinary MakeTroop command with exactly the discounted amount and checks one Slinger admission and the final balance. Both values and prices seed the managed menu state for a GUI pass and check hover gold, Ctrl maximum and button gating without physical input. Natural cargo delivery remains separate. |
| effects | Saves an active effect and reloads in a new session. Exercises buildings, group membership after spawn, ownership, stacking, projectile launch factors, shield loss, fire and two lethal rescues. The temporary owner and fear writes are restored under the same simulation lock. |
| absent | Starts a new game process without registering the effects. Loads the previous save and writes a new one. |
| return | Re-registers the effects. Checks notification, opaque state, elapsed time, exactly one confirmation and final removal. |
| editor | Applies and removes a maximum HP factor before leaving the editor without saving the map. |
| trap | Walks units across two real pits. Verifies trap consumption with and without protection. Separately invokes the native collapse calculation on a walkable occupied footprint. |
| area | Fires real projectiles at a well. Compares protected and unprotected area contacts. |
| blaze | Checks a hovel, then the campfire and a stone barracks missile parade ground. Exercises protection, the 490/500 reset boundary and half maximum. |
| camp-only | Scaled campfire reset and expiry without registering damage callbacks. |
| atomic | Overwrites only the fresh test save with seven 1 MiB contributions plus metadata. Requires refusal and byte-for-byte preservation, then loads the previous save twice. The deliberate capture failure produces an expected error log. Checks 1 HP through a halved maximum and expiry. |
| flight | Saves a targeted arrow in the air after its launch buff expires. Watches for a natural hit after reload. |
| gate-bridge | Add BugfixesAndQoL 1.0.279+ to the isolated layout with the mod and drawbridge fix enabled. Require all 17 gameplay adapters (including incoming fire) and damage registration. Exercise the same gate as the control, accepting exactly one direct hit per call and tracking secondary collapse separately. A surviving gate must keep the bridge. A lethal hit must remove it. |
| detection | Reload a variant rule and mark one of two observers. Compare the raw and adjusted minima for an assassin and an ambusher at 4x, 2x and 1x. Each pair must correspond to the same sampled positions within that phase. |
| gate | Without BugfixesAndQoL. Places a stone gate near the enemy keep. A maceman occupies the roof. Only the builder's category applies. Places an adjacent drawbridge using the fixture bypass and compares protected and unprotected direct attacks. |
| providers | Uses two independent BepInEx assemblies, verifies group stacking, 60% HP and native bar fields over 100 cycles. |
| control, endurance | Samples 512 tick intervals for each of five series. Control omits registrations. Endurance uses 0, 1, 3, 5 and 50 HP factors. The window between simulation callbacks at 499 and 501 includes event dispatch and HP reconciliation. It excludes the rest of the tick. |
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

## Independent providers

Use Build-Providers.ps1 with -First Alpha and again with -First Beta. Pass
-GameDir pointing to the game root and -Compiler pointing to Roslyn csc.exe.
Each invocation returns a fresh layout directory for EffectAcceptance.providers.
The two compilations of Provider.cs have distinct plugin and assembly IDs.
The second plugin depends on the first. Verify both PROVIDER_READY lines in
order and the PROVIDERS summary. The test removes the two contributions using
the public session handles. Dispose of the two test layouts after restoration.

## Multiplayer

Use MP-effects-host from MultiplayerAcceptance with its paired client and
the isolated layout. The host writes 52 and the client writes 53 into the
provider state. Both HP values must stay doubled through automatic repair.
The client must receive 52, both peers remove the effect, and both must
continue at the original maximum without another repair. Check EFFECT_ARROW for
the same serial and doubled damage after repair. EFFECT_FRACTION must show the
original maximum and 1 HP after the archer effect expires. Check both peer
summaries and restoration on both computers.

For contextual transactions build and run MP-mod-drift-host with the same
isolated layout and its paired client. Verify two EFFECT_REPAIR confirmations
per peer after the deliberate divergences. Wood purchase lots must be 38 and 76
for players one and two. The restored group must quote 20 and
44 for the two archer owners, scale speed to 6 and income to 5, and produce 5
for flour against 4 with no output supplied. These are simulation queries.
Check real multiplayer mode, both results and restoration on both computers.

## Siege ammunition

Build and run EffectAcceptance.ammo with the Extender and Fixes. This test
enables both ammunition values, saves the owner's catapult group, loads
the save and creates new engines. It executes native reload entries with
zero, nine and ten stone, checks wood, partial mixed delivery, a manual AI
request for twelve stone, free shots and original execution after removal.
It selects one live catapult and sends both the HUD command and native
key dispatcher with seven and eight stone. Check the localized rollover
text via the actual hover method. No physical input or pixel assertion.
The manual AI case does not wait for an AI actor to choose to fire.

MP-mod-drift-host deliberately diverges both package values on the client
and removes both on the next pass. After each transport repair, both peers
must log ammo=40/8 otherAmmo=20/10. The repair fixture evaluates synchronized
subjects. The fair command fixture below exercises physical debits.

Use MP-siege-ammo-host with BugfixesAndQoL on both peers. Its paired fixture
uses 40/8 for the host and 20/10 for the client. Verify synchronized debits,
a three-shot remaining capacity and repeated orders on full devices.

## Bedouin healing

Run EffectAcceptance.healing with Script Extender. Save a half-strength
healer group before creating the units. Load, spawn the swordsman and
healer beside one another and verify the restored group. Track the first
Pre event with both live IDs and compare the resulting body HP. The four
cases require 7 (9 x 0.5 x 1.5, rounded once), 0 (blocked), 3 (only three
points missing) and 5 (new table value after removal). The fixture restores
the original type table even on failure. No manual pulse or synthetic event.

The same scenario then adds a second healer and a second patient. With a
base of 8 the two healers deliver 4 and 12. The first patient initially
blocks recovery, then doubles it. Record every Pre event by map tick,
healer and patient. Require unique contacts and reconcile each live HP
delta, including a direct three-point write outside the pulse. Remove all
three factors and require both patients to receive 8 on each contact.

MP-mod-drift-host adds owner 2 healer and owner 1 patient rules. The client
starts with different multipliers and later removes both. Check healGiven=5
and healReceived=20 after each repair on both peers. This verifies the effect
session with simulated subjects.

MP-effects-host additionally seeds divergent healer and recipient rules
before repair and spawns two actual healers and two injured swordsmen
afterwards. Check the per-tick change for each patient. A positive delta
must be 15 with repaired factors (10 x 2 x 0.75) and 10 after removal.
EFFECT_HEAL_PAIR reports ticks in which both patients gained HP. Compare
the two reports between host and client. Acquisition can delay first contact.

## Demolisher shields

Run EffectAcceptance.shield with the Extender and default 40000 shield.
Start with 30001 points, save under a half-capacity owner rule and load.
The displayed pool is 15001. A native fire contact removes 100 shield
and 5 body points. An individual double-capacity effect should recover
29801 shield points. Remove the owner effect first and verify 48825 of
65535. Break the shield with fire and remove the last effect. Expect zero.
Inspect the three SHIELD_IMAGE files. The upper bar should show seven
tenths at 15001/20000 and 48825/65535, then disappear at zero. The lower
body bar must remain visible. The test uses the local player camera and
selection without global input.

MP-effects-host creates a second live unit. Host and client start with
30001 and 30002 shield points before projection. Both show 15001 at half
capacity. After the automatic resync and removal both must report
EFFECT_SHIELD restored=30001. Preserve the existing projectile and body
health assertions. The native conversion and HUD arithmetic are covered
by ShieldEffectTests in the SDK.

## Ranged attack frame interval

EffectAcceptance.interval saves a player and variant rule before spawning
the archers. After load, the ordinary archer should advance every three
ticks, the marked archer every six. During the draw add an individual
factor to reach one tick. On release remove the group and individual
effects and check the same projectile's serial, initial speed and angle.
Require real launch events on both archers and normal steps after removal.
Other firing carriers have static dispatch coverage in HealthNativeTests.

EffectAcceptance.cycle saves a cycle rule for a crossbow variant, reloads
and compares it with a normal crossbowman. A separate aim factor cancels
the slowdown only during aim. ATTACK_CYCLE records steps in preparation,
aim and firing, and real projectile launch ticks. The slowed shot interval
must exceed both the control and the interval after removing both rules.

MP-effects-host seeds different cycle, reload and firing factors on the
real archer before repair. Both sides must report EFFECT_INTERVAL
restored=12 reload=3 remaining=2 after removing the cycle first, remove
the other factors and complete the existing hit, HP and shield checks.

## Melee rate

EffectAcceptance.melee saves a variant rate, reloads, marks a live
swordsman and creates an adjacent enemy swordsman. Incoming damage is
blocked on both sides. Count real post-damage events per direction over
40 ticks each. Expect 60 with haste, 30 with both factors, 20 after
removing haste first and 40 after removing the remaining slow effect.
The opposite direction must stay at 40. MP-effects-host checks a
divergent factor on a swordsman, restoration to 1500 and removal to 1000.

## Compatibility review on 26 December 2026

Working trees based on APIShared 4d199837005555439e2dc845a612b3c3b7e06b3c
and mods 54a0fd87827c9d8dc992e668d7cb3950091e2775, including the uncommitted
detection and shared damage changes. Built APIShared 0.118.0 and
BugfixesAndQoL 1.0.279 using full workspace builds without installation.

- 311 reproduced an overlap at 7EE6B inside the 17-byte direct damage span.
  The consumer must no longer install an inline hook at this location.
- 318, gate control. Owner 2, occupier 1, HP 1000/500/1000. A blocked
  direct hit kept the bridge. An ordinary 20 HP loss removed it.
- 319, values. Saved scalars, local repair, monthly tax 10 to 15,
  four 1.25 batches yielding five units, Slinger preview and payment of 6.
- 320 exposed a test assumption. The final callback after destroying an
  occupied gate can be Collapse. Filter direct damage by kind and lifetime.
- 321, gate-bridge. Registration succeeded. Blocked hit, 20 HP loss
  and final 980 HP loss each reported one direct contact. The bridge
  survived the first two hits. The final event was Collapse.
- 322, paired 505, MP-effects-host with the gate-bridge layout. Host 13/13,
  client 6/6. Both reported APIShared as the owner. Repair at tick 617,
  projectile 150 to 300 damage, shield 30001 and health fraction 1/10000,
  detection 2000 to 1000, melee 1500 to 1000, interval 12 and reload 3.
  Both healer pairs agreed. Both plugin inventories restored and verified.

### Coverage limits

Registration checks catch conflicting hooks but cannot prove every combination
of active rules. The live gate fixture covers one small stone gate with one
attached bridge. Both stone gate types, mode filtering, request counts, signed
lethal thresholds and callback interaction are also exercised by the executable
SDK fixture DirectDamageSharesOneBranchWithDrawbridgeProtection.
This is not a two-bridge, manual demolition or area-damage playthrough.
The multiplayer effect repair scenario checks synchronized state and damage
with both mods present, without attacking a bridge. The compatibility run
uses the installed Extender in isolation from the external fixes package.
The SDK suite skips the optional friend assembly scan when no external
consumer paths are provided. See APIShared docs/EFFECTS.md for each value's
sampling time, ownership, rounding, saturation, exclusions and removal behavior.
