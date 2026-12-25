# Native market price query contract

Audited 2026-10-10 against CURRENT native SHA-256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Installed RedBird.Backends.NativeX64 SHA-256:
0843DD4C381A3E77DD6D8B51D5CCF95465B3FB49BFDF2980F39A212D774AADB0.

- Buy: RVA CEB10, 31 bytes, full function SHA-256
  5B45784D8B227D4BEB1AA822E6B12523BD9A0825EFA17764909A037E613C6C6A.
- Sell: RVA CEB90, 31 bytes, full function SHA-256
  D428FAE5C2A3BED0B48195B2661F56550E5B53F6E8EE9A603FADA56DAEE8F670.
- ABI: int(void* manager, int playerId, int good, int amount), RCX/EDX/R8D/R9D,
  signed EAX result. The helper does not read playerId. Good is sign-extended into
  RAX, indexing an eight-byte price pair at manager+1817B8 (buy) or +1817BC (sell).
  It computes signed (basePrice / 5) * amount, truncating division before unchecked
  Int32 multiplication. No native side effects occur inside either helper.

Complete audited callers:

| RVA | Meaning and consequence |
| --- | --- |
| 29650 | Buy execution: goods addition succeeds before gold/stat deduction and bookkeeping. |
| 3EC90 | AI planned-goods affordability: the same buy price must agree with 29650 execution. |
| 29700 | Sale execution: gold/stat update, goods removal and bookkeeping. |
| D78C0 | Ally goods transfer/request path: sell price feeds sender/receiver statistics. |
| D7AD0 | Ally delivery path: gold handled directly; other goods use sell valuation and update both statistics. |

These are native price queries, not general player-trade events or transaction
acknowledgements. Replacing a price does not cancel the surrounding caller. In
particular, replacing/vetoing with zero changes valuation/cost rather than aborting
a purchase. Consumer policies must remain deterministic and consistent across
planning, execution and ally valuation on every multiplayer peer.

Current semantic xrefs contain zero incoming targets into either complete helper
interior. The two functions have one straight-line block with a final return and no
internal branches. Exact full bytes are checked against the installed file and live
entry. APIShared 0.6 owns both helpers, and consumer AI classification stays private.

Only the installed NativeX64 NativeDetour Indirect schema is accepted. It requires
six patch bytes, extends to ten bytes (MOVSXD 3 + table MOV 7), and resumes at +10,
the five-byte MOV EAX,66666667. FollowJumps=false; no alternate schema is attempted.
After commit and before publication, validate Scheme, DisplacedByteCount,
TargetAddress, ChainDepth, FF25 patch, NOP padding, pointer slot, hook entry,
relocated bytes, trampoline jump to +10 and untouched remaining helper bytes.
Private executable fixtures use the productive backend and validator, invoke the
actual native ABI over signed/overflow cases and exercise changed-continuation
rejection. They are not X64InlineHook probes. Published runtime hooks and static
roots remain for the process; only an unpublished failed transaction can roll back.

The Script Extender 2.14.1 and canonical Fixes v1.26.3 source searches found no owner
of these two helper entries. Occupied entries or unknown native hashes fail closed.
Evidence and caller exports are retained in .inspect/APISharedHookAudit. This is a
static/backend contract audit; no interactive host/client gameplay run is asserted.
## Base-price composition and HUD limits (2026-11-04)

The current packed Int32 buy/sell table is at manager offsets 1817B8/1817BC,
stride eight; absolute VA 1837ED9C8. Composition belongs at this base-lot level,
not at completed helper totals. Manual/auto/HUD callers retain their respective
native arithmetic. Defaults are separate from the mutable current table.

The installed canonical DLL hash was rechecked before decoding 19EC2E..19ECD7
with Capstone. The native report builder calls CEB00 at 19EC2E, stores AX as the
buy lot price at 19EC33, then the 25-good preview branch at 19EC82..19EC92 uses
16-bit shift/add to multiply that price by five. A composed positive buy base
must therefore be at most floor(Int16.MaxValue / 5) = 6553. The same preview
calls CEBB0 at 19ECB0 and stores AX at 19ECB5; its division-first 25-good sell
arithmetic permits base prices through 6554 because floor(6554/5)*25 = 32750,
whereas 6555 produces 32775. These limits protect displayed prices as well as
base storage; merely capping the buy base at Int16.MaxValue is insufficient.

APIShared's shared base-price broker reuses the existing CEB10/CEB90 owner and
keeps legacy total vetoes authoritative. The AI projection changes only the
base cell around the original straight-line helper, restoring it afterward;
no caller arithmetic or native damage/trade instructions are changed.

## Persistence of the price table [Scope: Vanilla]

Static audit of 2026-11-10 (hash FBCB9319...31E2); nothing executed in the game.

- The current table (RVA 0x37ED9C8, 25 goods x 8 bytes) lies inside save section id 0x3FF (section table
  0x336B20, pointer 0x37ED180, length 0x82474). Both .sav and editor .map files therefore store it.
- The file reader 0x87D0 has exactly three direct callers: 0x85496 (DLL_LoadSaveGame, 0x853F0), 0x94B15 (skirmish
  start, 0x94350) and 0x1006D7 (other map starts, 0x100530). Both map-to-play starts copy the static default prices
  into the table after reading the file (0x100530 through `call 0x102FC0` at 0x1023C3; 0x94350 through its own loop
  at 0x967C0..0x9696E, read from disassembly only). Prices stored in a map never reach a played mission.
- DLL_LoadSaveGame resets first and reads afterwards, so a save and a map opened in the editor keep the stored values.

## Player-dependent purchases and sales (2026-12-25, Vanilla)

Static disassembly of installed FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2,
direct E8 scan, comparison with MANUAL_MARKET_LOTS and managed report consumers.

- CEB00 accepts manager, player, good. D70CF checks funds before submission,
  D5A42 checks again before B58B0 and deducts only after success, 19EC2E
  publishes the lot. Large purchase multiplies by five. CEB50 and CEBB0
  use CE5E0 and CE630 respectively. The 25-unit sell bound above does not
  cover every case. At stock >= 200 the large quantity is 200, so a lot of
  819 gives 32600 and 820 gives 32800 before signed 16-bit display storage.
- D1B4E calls D0380 for the player slot. Its only read of the input RCX
  forms R15 at D040A (manager + 1817C0, good 1). The loop advances eight
  bytes per good through ID 24. D0465 multiplies surplus by the sell lot
  before division by five. D0515 divides the buy lot by five, D0523
  substitutes one if zero. The wallet must be positive. D054E checks
  space and D0574 adds before charging at D0596. The trade-post gate at
  D03AE checks the positive ID, without dereferencing a building.
- CEB30 has no player. It reads the shared sale value per unit. It serves
  asset valuation and the fixed-price field at 19EC6D. MainViewModel
  UpdateSHGoodsData reads that field even at zero stock. Its cache combines
  buy and sell with bitwise OR, so changing one field need not update a label.
