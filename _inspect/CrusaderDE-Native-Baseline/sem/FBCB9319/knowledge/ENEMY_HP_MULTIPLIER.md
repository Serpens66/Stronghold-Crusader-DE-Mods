# Enemy HP: offline team reference and real multiplayer gate [Scope: Vanilla]

Static audit, 2026-11-04. Installed native SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Installed managed SHA-256:
`BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`.
Both installed binaries were hashed against CURRENT.json / DATABASE_INFO.json.
No new game or real host/client acceptance run was performed.

## Producers, mode gate and team reference

The hash-matched managed export `Platform_Multiplayer.cs:3923` starts an actual
network game through `initMultiplayerGame(skirmishGame: false, ...)`, including
the Coop arguments. Human players and AIs are registered separately before the
native map load at line 4029. Offline `FRONT_Multiplayer.StartSkirmishGame`
instead passes true (line 9963). The native export
`DLL_PreInitMap_Multiplayer`, RVA `0x86270` (confirmed export/signature), assigns
state VA `0x188574B90` to 99 for offline skirmish and 1 for real multiplayer.
This was independently decoded from the installed PE: test at `0x86352`,
conditional selection at `0x8636E`, store at `0x86377`.

`DLL_ApplyMultiplayerSetupData` (`0x81050`, confirmed export) delegates to
`0x26370` (candidate generated name). Its advanced-option branch copies the
Enemy HP enum to manager + `0x27A004`, VA `0x1887EE324`; neither branch writes
the effective per-owner table at VA `0x183666058 + playerId * 4`.
Do not equate the stored global option with an applied HP multiplier.

The common skirmish map initializer `0x94350` (candidate generated name) saves
and restores the native mode around map loading. Its ordinary Enemy HP table
writer requires mode 99 or 0. Installed machine instructions `0x95449..0x95450`
compare against 99, accept zero, and branch past the table writes for other
values. The alternative built-in Trail difficulty branch also requires 99.
Consequently a regular new real multiplayer game (mode 1) does not apply this
global Enemy HP option to human players or AI players, regardless of teams.
There is no host-team exemption calculation or per-human enemy calculation in
that path. Map-specific/saved values and independent Lord profile HP are separate.

In the eligible offline path, the initializer compares each player's team with
the team of the native reference/view player; equal teams retain their existing
modifier. Offline skirmish first selects player 1. With the spectator flag set,
it selects the first occupied AI lineup slot (`0x94646..0x94675`), which is player
1 when occupied. Vanilla's managed spectator startup removes the human member
and issues the spectator action before loading the map
(`FRONT_Multiplayer.cs:5575`, `10045..10049`). Thus the reference AI and its team
can retain normal HP while opponents get 150%. This is a team comparison, not
an AI-classification test. Unassigned lobby teams are given distinct native
team identities earlier in the initializer.

## HP consumers and alternate writers

The reset/default paths initialize the per-owner modifiers to enum 1 (normal).
The new-game normalizer `0x197EF0` and type/spawn initializer `0x19A240` read
the effective modifier using the unit's one-based owner. Enum 3 scales default
type HP by signed `6 / 4` (150%), with integer truncation. Both current and
maximum HP are assigned; there is no owner-1 exception in the consumer.
`0x17FEF0 -> 0x19A240` initializes a newly allocated unit; the Lord caller
`0xC23C0` can subsequently multiply both HP fields by the AI profile's Lord HP
percentage. This latter gate accepts native state 1 as well as 99, so different
AI Lord profiles can still have different HP in real multiplayer.

The remaining audited per-owner table writers are reset/default initialization
and mission initialization `0x100530`; the mission branch uses difficulty/team
state and is not the ordinary network map-start path. Type/reset consumers
`0x195D10` and `0x19C760` use `0x19A240`, not the global advanced option.
Save load `0x19A8C0 -> 0x19C300` can normalize full-health units from the
per-owner table; it does not apply the global Enemy HP setting anew. The older
format migration `0x19BF70` is not a universal load step. See the existing
ExtraFeatures session callback audit for these independently audited HP paths.

## Object classes: civilians and buildings (2026-11-04)

The modifier block in the common unit type initializer `0x19A240` is
unconditional with respect to unit type: it reads the controlling owner at
manager-relative record offset `0x6EE`, the default HP indexed by type, and the
owner modifier before storing current/max HP. There is no military/Lord-only
predicate. Thus civilian workers and peasants are covered, as are military
units and mobile siege units created through the same initializer. The existing
unit normalizers `0x197EF0` and `0x19C300` likewise have alive/health gates, not
military-type gates. The factor applies only when the unit's effective owner
has the non-normal modifier; neutral ownership is not an enemy player bonus.

Building spawn `0xB47E0` instead reads default HP directly from VA
`0x1802E7510 + buildingType * 4` and stores the low word in current/max HP at
manager-relative record offsets `0x168/0x16A`. Independently decoded installed
instructions `0xB4C89`, `0xB4C92`, `0xB4C9B` confirm that direct load/store chain.
The owner-dependent fields and type-specific spawn branches do not multiply
building HP by Enemy HP. Building default-table readers/normalizers `0xCA110`
and `0xCA5F0` also use the building-type table, without the per-owner unit HP
modifier. Ordinary buildings therefore receive no Enemy HP bonus. Mobile siege
units should not be classified as ordinary buildings for this conclusion.

All internal function names above remain candidate labels; the statements
describe inspected hash-bound control/data flows, not newly published APIs.
The conclusions concern the vanilla global Enemy HP option. They make no claim
about arbitrary external HP writers or about runtime acceptance of mods.

## Initialization identity and safety audit (2026-11-04)

The same canonical hash was checked during the shared-HP implementation. The
three direct callers of type initializer `0x19A240` are allocator `0x17FEF0`,
same-slot transition `0x195D10` and bulk reset `0x19C760`. Installed machine code
writes the fresh unit GlobalId at `0x17FF74` and alive state NeedsInit at
`0x17FF99`, before calling the initializer at `0x180000`. The initializer writes
the final type at `0x19A27B`. The remaining allocator path does not replace this
identity. Same-slot transitions retain GlobalId and set IsAlive at `0x195D3D`
before the call at `0x195DF6`; bulk reset accepts existing states 1/2 before the
call at `0x19C7B3`. Thus an observer can queue the concrete identity on return,
but cannot use unchanged slot/GlobalId/type as proof that no reinitialization
occurred. Completed outer initialization still matters for subsequent Lord
profile HP and building integration.

Native unit percentage readers use signed Int32 current HP times 100, giving a
safe coordinated unit maximum of 21,474,836. Building health is signed Int16
current/unsigned Int16 maximum at record `0x10C/0x10E`; repair `0xD5030` also
multiplies current HP by positive wood/stone costs. A safe positive building
maximum is at most 32,767 and Int32.MaxValue divided by each positive repair
cost. These are arithmetic bounds, not evidence of a Vanilla scaling policy.

Siege tower unit58 and its later building69 are linked by the unit's building slot
`0x334` and building `0x110/0x114`. Deployment `0x15ECE0` can occur later;
both damage directions (`0x7EB00`, `0x15ECE0`) use a signed Int32 product involving
the unit maximum and building health. Scaling both independently can overflow
even while their individual storage bounds are respected. The common coordinated
bound must additionally satisfy unit maximum times proxy maximum <= Int32.MaxValue.

## Wounded records through multiplayer repair and save load (2026-11-23)

On the same native hash, Chore56 (`0x15710`) copies the `0x490` unit record
and Chore57 (`0x158B0`) copies the `0x32C` building record into the destination
slot in their unpack paths. Neither transfer executes the respective new-object
initialization path. The unit rebuild at `0x187B30` does not manufacture a new
unit type-initializer observation for the replaced identity.

The save-load unit normalizer at `0x19C300` skips its maximum and current HP
stores for a wounded record whose current HP is below its maximum. The
building normalization path through `0xCA110`/`0xCA5F0` similarly leaves a
wounded record's maximum in place in that comparison branch.

### Shared HP after a repaired replacement [mod integration]

The private basis ledger is absent from the native transfers. If the repaired
identity had no basis on the client, a subsequent save can omit the old slot's
row while retaining the complete-ledger flag. On load, the initial scan can
then mistake the already scaled maximum of the wounded replacement for its
original basis. The opt-in HP resync record carries the host's proven basis and
generation to the repaired identity. This is a static explanation with offline
component coverage. The paired repair/save/reload case remains a game test.

## Direct combat and environmental HP writes (2026-12-08) [Vanilla facts]

Static review of the installed FBCB9319 DLL used the unit current-HP field at
manager + slot*0x490 + 0xA20, plus the paths that mark a death before writing HP.
Alongside ordinary melee (0x199110) and fire (0x192400), these paths are distinct:

| Site | Native inputs and effect |
|---|---|
| 0xC1C19 in 0xC1B40 | RCX is the unit slot byte offset. Subtracts EDX, the percentage of that unit's maximum HP, for each unit in the building area. |
| 0xC71CB in 0xC70B0 | R8 is the unit slot byte offset. Adds -18000 to EAX (current HP) before storing and setting the killing pit used flag. |
| 0xDD8D5 in 0xDD6C0 | RDI is the unit slot byte offset. Subtracts EDX for the Extreme volley; the positive-HP path reloads the original EDX from [RSP+0xE0] before selecting the next target. |
| 0x1928E0 in 0x192750 | RSI is the unit slot byte offset. Subtracts disease damage in EDX and bypasses the common projectile damage block. |
| 0x192F7E in 0x192750 | RSI is the unit slot byte offset and R9 is the unit manager base. The threshold branch uses EBX and R10D. Damage above the threshold can mark death and write zero HP before the common projectile block. |
| 0x192D06 in 0x192750 | RSI is the unit slot byte offset, R9 is the unit manager base, and EBX carries damage. This block precedes distance scaling and the common projectile stores for body HP (0x193131) and shield HP (0x1930EF). |
| 0x192490 in 0x192400 | RBX is the unit record anchor and DX still contains incoming Demolisher shield HP. The clamp and subtraction compute AX before the store at 0x1924A1. This predates the main fire-damage calculation at 0x1924B0. |

In the same projectile function, the entry stores the original target ID at
[RSP+0x28] (0x192776). At the common projectile calculation (0x19307E),
[RSP+0x30] still holds the prologue-saved R15. At 0x192755 the function saves incoming RCX, the manager base, at entry RSP+0x08. Seven pushes and a 0x30-byte allocation make that slot [RSP+0x70], read into R9 at 0x192B93 for the threshold path and 0x192CEF for the regular path. RSI gets the sign-extended target ID times 0x490 at 0x19276C–0x19276F and keeps it through both paths.

### Script Extender projectile event identity [external integration]

The installed Script Extender 2.15.0 assembly and the local 2.15.2 source tag
use the same stack reads for both `OnUnitTakeProjectileDamageEx` (0x19307E)
and `OnUnitKilledByProjectile` (0x193363). Both read target ID at
[RSP+0x30] and projectile ID at [RSP+0x50]. These slots contain saved R15 and
saved RDI, respectively. Within the function, target ID is [RSP+0x28] and
projectile ID is R13 / 0xE8, from the incoming R8D argument. The Ex event
correctly reads source unit ID from the word at [RSP+0x80] and damage from
EBX. Its context-hook register mask currently omits R13.

An offline probe executed the installed Ex callback via a native-to-managed
thunk in the installed Mono runtime. With distinct sentinels in the saved
register slots, the event reported both sentinels as IDs. Applying an
isolated `SafeIlHook` edit redirected the victim and projectile reads to
[RSP+0x28] and the supplied test R13, respectively, through the same
already-published thunk. The correct attacker ID, incoming damage and
subscriber-adjusted EBX result were preserved. This proves callback
correction with a populated R13. The live Extender registration was not
altered by the probe.

Independent audit on the same installed image (2026-12-08): the four direct
collision calls at `0x9CA14`, `0x9CAC9`, `0x9CB98` and `0x9CC65` in
`0x9C730` pass the actual hit slot in EDX and the active projectile slot
in R8D. The projectile function writes the target at `0x192776` and
computes the projectile stride product at `0x192784`. Neither changes on the
paths reaching either callback. The common damage site precedes the shield
and body HP writes. The kill site follows the zero-HP and prior-death checks
and the first death-marker write at `0x1932FC`, while the subsequent state
writes are still pending. Disease and the earlier lethal shortcut can bypass
these sites. The kill registration uses RedBird's default All mask. Only the
Ex registration needs the extra R13 bit. RedBird always records original RSP.

The APIShared bootstrap correction was tested offline against both installed
Extender binaries observed on 2026-12-08 (2.15.0 SHA-256 `E4E4694D…`
and 2.15.2 SHA-256 `56C2C172…`), with RedBird 1.6.0 and the same game
image. In the installed Unity Mono runtime, the early callback applied the
managed constructor hook. The registration helper selected the corrected
callbacks after checking the mapped DLL and snapshot bytes. RedBird-generated
stubs then called both callbacks from native code with distinct stack and
register inputs. The Ex subscriber's write was restored to EBX. This fixture
did not run the Extender constructor, commit its transaction or start a game.

Live acceptance on 2026-12-08 used Extender 2.15.2 (`56C2C172…`),
APIShared 0.87.3 and Improved Hunters 1.2.8 with `CollectFreeCorpses`
enabled and improved pathfinding disabled. The bootstrap logged both corrected
registrations and the Extender reported both native hooks installed on each
computer. The fixture cleared the stored target of a live Hunter arrow after
spawn and let native flight and collision run. It did not write the mod's
corpse assignment. In a real match with two human peers, both reported shooter
10, victim 4, projectile 25, death and assignment at tick 2117, and the Hunter
walking to corpse 4/1080 at tick 2182. The single-player check reported shooter
19, victim 18, projectile 25, death and assignment at tick 1517 and the Hunter
walking to corpse 18/1081 at tick 1582. The controlled mismatch verifies the
assignment path independently of how often natural stray hits occur.

## Direct unit healing writes (2026-12-08) [Vanilla facts]

On the same FBCB9319 image, the Bedouin healer update at 0x174100
reads current HP at 0x174912 and adds the per-pulse heal at 0x17491A.
R9 carries the recipient slot offset, R13 the unit manager. The 16-byte
block at 0x174928 stores the candidate HP from EAX and branches to
0x1749C7 if it is below the maximum in ECX. Otherwise it stores the
maximum at 0x174938 and picks a new target. For a target the healer is
already treating, the earlier equality check can admit HP above the
maximum after an explicit maximum change. A zero heal alone can then
lower HP through the clamp.

Extreme area healing calls 0xE1E70 from 0xCD759. The candidate at 0xE1FCE
is current HP plus the cast amount. R8 is the per-recipient slot offset,
R14D is the cast amount shared by the loop, EDX the candidate HP, and
ECX the maximum HP. The 22-byte block at 0xE1FCE stores EDX and clips it
to ECX when necessary. The successor at 0xE1FE4 computes the health
percentage. The next recipient reloads its own current and maximum HP.
Both write spans have no incoming branch into the overwritten instructions.

## Siege deployment links and trap sources 2026-12-24 [Vanilla facts]

Confirmed for the native hash above. After the call at 0x15FAF9 the successful
deployment path stores the building slot at 0x15FB21 (unit manager + slot
times 0x490 + 0x990, unit field +0x334). At 0x15FB38 it reads the unit
global ID from +0x6F0, then writes the unit slot and global ID at 0x15FB40
and 0x15FB49 (building manager + slot times 0x32C + 0x16C/0x170,
building fields +0x110/0x114). The jump at 0x15FB51 exits without writing
unit +0x364. That field may be zero. At 0x15FD05 the reverse projection
uses the forward slot and checks building type 0x45 before projecting
building maximum times unit current divided by unit maximum. In the other
direction 0x7F67D and 0x7F699 use the building's unit slot and global ID.

The killing pit check reads the victim's current tile at 0xC70DA and the
building slot from the tile grid at 0xC70E2. R8 remains the unit byte
offset throughout the HP debit. R9 becomes a building pointer by 0xC7146.
The pit is marked used at 0xC724B independently of the remaining body HP.

## Campfire and parade ground fire 2026-12-24 [Vanilla facts]

For this DLL, the special fire path uses 490 at 0xC628B. After the
one-point debit at 0xC65D8, 0xC65E6 compares the remaining health
against that threshold. Signed greater or equal branches to 0xC662C.
The fall-through writes a literal 500 at 0xC65EF and performs the fire
cleanup. This is independent of the building's current maximum. With
a modded maximum of 250, the live campfire therefore reached 500/250.
The 490/500 ratio describes the vanilla threshold for this path only.
