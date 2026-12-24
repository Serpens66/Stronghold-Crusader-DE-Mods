# Extreme Power mana identity, regeneration and spending [Scope: Vanilla + mod integration]

Static audit, 2026-12-13. Canonical installed `CrusaderDE.dll` SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` matches CURRENT and the semantic dataset. Addresses are RVAs, preferred image base `0x180000000`. **Confirmed static**: native address identity, field width, signed comparisons, bounded regeneration and dispatcher spending contract. No runtime/game tests.

## Evidence, provenance and limits

Actual Binary Ninja function information, decompilation and disassembly: [mana-evidence.json](../binja/mana-evidence.json), covering `0xCDB20` and `0xCD630`. Independent canonical PE hashes and critical Capstone instruction slices: [mana-crosscheck.json](../binja/mana-crosscheck.json). Existing Ghidra `query.ps1 function` provides the updater, dispatcher, selection `0x105510` and caller `0xCDE60` as a third static reconstruction. `0x137DD0` is a manager-relative data displacement, **not a function RVA**; querying it as a function cannot establish an entry.

Prior sources: [EXTREME_TROOPS.md](EXTREME_TROOPS.md), [EXTREME_POWERS_FINDINGS.md](../../../../../Findings/EXTREME_POWERS_FINDINGS.md), and current mod sources named below. This bounded audit reconciles the formerly unconfirmed counter with the mana field; it does not repeat every Power effect, establish full scheduling cadence in seconds, validate every mana writer/save/repair path, or constitute a complete review of the consuming mods.

Semantic DATABASE_INFO records Script Extender commit `40cf03c117abe9f89b07afb2d9040fd5c365b522` / tree `1fcb7c6353b27ba6109b930e86a6df56c2873561`. The source checkout inspected on this date instead has HEAD `3c1455ecbdc97dabe75bfc05e1d0ddbe1bfa07ff`. Do not treat those source identities as interchangeable. The local built `shcde-script-extender/src/SHCDESE.BepInEx/bin/net481/SHCDESE.dll` has SHA-256 `F105F24D7AEA03071B8333CF0A984039832B6661AA06CC23D762D0D1021DF2FD`; IL confirms a packed sequential resource type of size22588, the UInt32 mana field, resource offset constant `0x1343FC`, and getter/setter field access. The exact current SDK field offset comes from its source layout and corroborating native address algebra here, not a separately executed runtime reflection/layout probe. This does not claim that every mod's last compiled artifact uses that same DLL.

## One field, four address origins [Vanilla facts]

The native player-manager image anchor is `0x366C210`. Let `p` be the native one-based player ID 1..8, and `s = 0x583C`:

| Origin | Mana address relative to image base |
|---|---|
| `0xCDB20` first-loop basis R8 plus local displacement | `0x366C210 + 0x134480 + (p-1)*s + 0x3950` |
| Raw manager-relative record | `0x366C210 + 0x137DD0 + (p-1)*s` |
| Public resource-view origin, source vocabulary | `0x366C210 + 0x1343FC + (p-1)*s + 0x39D4` |
| Selection/dispatcher, and ExtremePowers direct pointer | `0x379E7A4 + p*s` |

All four expressions are identical. In particular `0x134480 + 0x3950 == 0x1343FC + 0x39D4 == 0x137DD0`; the loop basis is `0x84` bytes after the public resource view. `0x366C210 + 0x137DD0 - 0x583C == 0x379E7A4`. Player1's mana is image `0x37A3FE0`; nominal `0x379E7A4` is the player-zero formula anchor, not player1.

`0x137DD0` therefore is the same mana DWORD, not a separate unidentified counter. The older `EXTREME_TROOPS` expression `manager + 0x137DD0 + player*0x583C` needs a **zero-based** player ordinal to be exact; for one-based player IDs use `(p-1)`. Mixing these two conventions selects the neighboring record.

## Regeneration contract [Vanilla facts]

`0xCDB20(RCX = playerManager)` is a bulk resource-statistics update. `0xCDB54` initializes R8 to manager `+0x134480`; the loop adds `0x583C` at `0xCDE14`. Its eight iterations correspond to public resource records1..8. At `0xCDD87` it reads a DWORD from `[R8+0x3950]` and at `0xCDDC5` writes the incremented DWORD back.

The relevant gates are:

1. Game-type DWORD image `0x3665F28` must differ from1 (editor in existing baseline vocabulary).
2. If peace-time byte image `0x38722DC` is nonzero, native mode DWORD `0x8574B90` must be0 or99. With a zero peace byte, this mode restriction is bypassed.
3. Current mana, interpreted as **signed Int32**, must be <7000 (`CMP` / `JGE` reject). This is an eligibility threshold, not a general clamp: existing values >=7000 are unchanged, and negative signed values are eligible.
4. Unit-bound DWORD image `0x3668E34` >3000 bypasses the cadence test. Otherwise the signed simulation-tick DWORD image `0x3665F58`, divided with truncation toward zero, must have remainder2 on division by3.

On passing all gates, it writes current+1. There is no separate Extreme-Powers-enable flag, alive-player, human/AI or per-player active-slot predicate in this regeneration body. The eight record updates alone do not prove eight active players or that the caller executes on every wall-clock frame/tick. Ghidra and the canonical direct call at `0xCE25E`/`0xCE261` show `0xCDE60` passes its player-manager argument; that caller has its own update/session gates, so this audit expresses cadence per eligible call rather than seconds.

Immediately following, `[R8+0x3954]` is a **different DWORD**. A positive signed amount transfers min(amount,10) from it into `[R8+0x488]`; that adjacency is the incoming-gold path, not a second mana accumulator. The Power5 branch of `0xCD630` writes image `0x379E7A8 + p*s`, exactly mana+4, before the common mana deduction.

## Spending confirms gameplay meaning [Vanilla facts]

Selection `0x105510` obtains the local player, computes its stride, and reads image `0x379E7A4 + p*s`; its ordinary cost is `(powerId+1)*636`. Dispatcher `0xCD630` takes player EDX, power R8D and target tile R9D; incoming RCX is not the mana record origin. It sign-extends player to form the same `p*0x583C` displacement and computes the Int32 cost `(power+1)*636`.

At `0xCD662`, signed mana < cost returns without executing an effect or spending. An unsigned power-ID range check rejects values outside0..7 at `0xCD66F`; for valid IDs the switch executes the selected native effect, then common `0xCD814` subtracts cost from the **same DWORD**. This read/spend chain closes the field's mana meaning independently of the SDK name. A supported spawn branch still reaches common deduction if its allocator returns0; the deduction does not prove that units were created. Effect internals and all targeting/chore admission are outside this bounded audit.

## ExtremePowers consumer [mod integration]

Current sources: `ExtremePowers/api/Native/NativeExtremePowersSignatures.cs`, `NativeExtremePowersRuntime.cs`, and `RegenerationAccumulator.cs`. `PlayerMana(p)` uses image `ManaRva=0x379E7A4 + p*PlayerStride(0x583C)` and uint pointers, matching the proven native address. Selection temporarily compensates native cost and restores prior mana in `finally`; final dispatch either uses its replacement/tuned-effect branch and configured charge or compensates the native cost before the original dispatcher. These observations identify the field consumer, not a new correctness review of every branch.

The resource hook snapshots players1..8, invokes original `0xCDB20`, then scales only `before<7000` and exact unsigned `after==before+1` deltas, with per-player hundredths remainders and a cap7000. Unchanged values are skipped, other deltas remain unchanged. Percent100 keeps Vanilla; supported percent0..1000 can suppress or multiply confirmed increments. It also checks session readiness and fractional-repair readiness. A CheatMod refill outside this original call is not itself a qualifying +1 regen step. Native signed behavior for malformed/high-bit mana differs from the mod's uint safety boundary; no successful handling of corrupt mana is claimed.

## CheatMod and Spectator consumers [mod integration]

`CheatMod/src/CheatModRuntime.cs` uses `SetLocalPlayerExtremePowersMana(playerId,7000)` for valid active non-AI players when its map/settings/Extreme-Powers-enabled gates are true and the APIShared simulation tick is divisible by40. This is a direct refill, independent of Vanilla's modulo3/unit-bound gate. The source API setter casts Int32 to UInt32 and writes the resource field; it does not clamp its argument to0..7000. CheatMod supplies the valid constant7000.

`Spectator/src/TestToolsPowers.cs` reads/writes `resources->r_ExtremePowersMana` for its selected actor, both during native selection and final test Power execution. `Spectator/src/TestToolPolicies.cs` implements `WithoutCost`: save prior uint mana, write the required amount for the enclosed operation, then restore prior mana in `finally`, including exceptions. Required amount is the maximum of configured cost and the ordinary native cost for the selected/native ID. This is a temporary test-tool balance substitution, not Vanilla regeneration or permanently free Powers for all players.

These consumer statements are source-only observations. No game, editor, save/load, concurrent-writer or multiplayer acceptance is added.
