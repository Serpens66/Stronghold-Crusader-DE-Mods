# Live state access: manager globals, record layouts and read consistency [Scope: Vanilla + mod integration]

Observation date: 2026-11-14. Native canonical installed DLL SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, installed Script
Extender 2.14.4.0. RVAs below are evidence for this image only. Verification path: run
`Shared\Tools\GameMemReader` (`globals`, `layout`, `status`, `units`) against the installed game.

Evidence came from two kinds of runs:
- A read-only external pass during another session's test, on the map `4spielerkarte`, about
  400 units and 210 buildings.
- Two of our own runs with `test_dustynoattack.sav` (map `AI - Brother's Strife`, about
  1970 units and 535 buildings), with `Testmods/GameStateProbe` and `AutoLoadSave` installed
  and `RandomEvents` removed.

## Manager globals and ID bases [Vanilla facts]

The globals were resolved with the Script Extender's own AOB patterns
(`GameGlobalsManager.cs`). The patterns were scanned in the unmodified DLL file and the first
instruction was decoded with Iced:
- 103 of 103 patterns resolve. 66 are RIP-relative and 37 are plain `[reg+disp]` displacements.
- The patterns for `GameTileManagerVA` and `GameGatehouseManagerVA` are identical apart from a
  stray escaped quote, so both resolve to the same address, `0x405EDB0`. This is a property of
  the Script Extender's patterns, not a Vanilla fact.
- `GlobalImprovedSiegingBehaviourVA` matches twice. The first match is used.
- At runtime, `module base + RVA` equals the absolute VA the Extender logged for unit, building
  and player managers, game tick, local player and tile manager (module base `0x7FFC75810000`
  in that run).

| Global | RVA | Kind | Runtime use confirmed |
|---|---|---|---|
| Unit manager (`GameUnitManager`) | `0x67E8400` | rip | Yes. Unit records decode to plausible type, owner, position and health. Same as the code anchor in [MOVE_STAGER_DATA_ANCHORS.md](MOVE_STAGER_DATA_ANCHORS.md). |
| Building manager (`GameBuildingManager`) | `0x64CCBB0` | rip | Yes. Keep and keep doors of player 1 decode as building IDs 1–3. |
| Player manager | `0x366C210` | rip | Yes. Player resource records are at `+0x1343FC`, stride `0x583C` (22588), 1-based player IDs 1–8. |
| Tribe manager | `0x7CC6720` | rip | Matches the code anchor in MOVE_STAGER_DATA_ANCHORS.md. Not read at runtime. |
| Tile manager | `0x405EDB0` | rip | Yes. Packed grids are at the Extender's `GameTileManagerView` offsets. |
| Map row lookup table | `0x402FF2C` | disp, module-relative | Read. Row starts for y=400/401/402 were 160400/161199/161996. |
| Game tick | `0x3665F58` | rip | Yes. Increases monotonically while the game runs. |

Record layout, confirmed at runtime with the stated record sizes:
- **Units:** `GameUnitManager+0x65C` is the start of the unit array; slot 0 is reserved and
  unit ID *n* is at `+0x65C + n × 0x490`. The capacity is 10,000.
  - `r_AliveState` (`+0x88`, Int16) was `IsAlive` (2) for every non-empty slot.
  - The other confirmed fields are `r_UnitChimp` `+0x8A`, `r_GlobalId` `+0x94`, current tile
    X/Y `+0xC0`/`+0xC2`, `r_CurrentHealthPercentage` `+0x2D0` and `r_TribeId` `+0x2D4`.
- **Buildings:** `GameBuildingManager+0x5C` is the start of the building array; building ID *n*
  is at `+0x5C + n × 0x32C` (812 bytes). The capacity is 4,000.
  - The confirmed fields are owner `r_PlayerIdOwner` `+0xD6`, `r_BuildingType` and the origin
    tile `+0xEE`/`+0xF0`.
- **Players:** `GamePlayerResources` is 22,588 bytes. Popularity, peasant counts and total goods
  are plausible for the local player.

## Counters change during a simulation tick [Vanilla facts]

These are single observations, confidence `probable`:
- Read from outside in the middle of a tick, `GameUnitManager.r_TotalUnits` (`+0x4`) was 521.
- In the same second, read from inside the tick callback, it was 1971 (`r_NextUnitId` 1982).
- A full scan of `r_AliveState != 0` found 1972 units both from outside and from inside.

So Vanilla rebuilds this counter during the tick. A reader outside the simulation thread must
not treat aggregate counters as consistent with each other or with the record array. Per-record
fields from outside can come from different tick phases; for example, a unit's animation frame
jumped back and forth across 20 reads 50 ms apart.

The simulation tick (the Extender's `OnTick`) ran on a different managed thread from the Unity
main thread: thread 16 versus thread 1. The Extender's tick number is its own counter starting
at 1 after loading. The native game tick was about 215,000 at the same moment.

## Tools and usage [mod integration]

- **`Shared\Tools\GameMemReader`** (net10.0 console, read-only)
  - What it does:
    - Opens the process with `PROCESS_VM_READ` only and needs no mod installed.
    - Resolves the globals as described above and caches them per native hash and Extender
      source.
    - Takes field names and offsets from the installed `SHCDESE.dll` via reflection. Every
      struct size is checked against the runtime size, and `layout <Type>` prints the offset
      table.
  - Commands:
    - `status`, `units`/`unit <id>`, `buildings`/`building <id>`, `players [id]`
      - Field selection: `--fields a,b|*` and `--all-fields`.
      - Filters: `--where field=value` matches a number or an enum name.
    - `struct <Type> <addr>`, `read <type> <addr>`, `raw <addr> <len>`
    - `grid <GridName> x y [w h]`
    - `globals`, `types`, `layout`
    - Common options: `--repeat`, `--interval`, `--compact`.
  - A full read of the unit array (11.7 MB) took about 2.4 ms.
- **`Testmods\GameStateProbe`** (BepInEx, `NetworkMode=0`, development only)
  - Runs a line-JSON server on `127.0.0.1:47811`.
  - Commands run either inside `OnTick` (`context tick`, consistent between ticks) or on the
    Unity main thread (`context main`, which also works while paused). `auto` chooses tick while
    the simulation is running.
  - Commands:
    - `mem`/`memv` copy memory in-process. Each page is checked with `VirtualQuery` first, so
      invalid addresses are rejected cleanly (verified with `0x10` and an unmapped range).
    - `eval "Type::Member.Member[i].GetX()"` reads managed state (Vanilla, Extender and other
      mods).
      - Only read-style methods are allowed (Get/Is/Has/Can/Count/Find/Contains/ToString).
      - `SetCurrentYear` was correctly rejected.
      - `MainViewModel.Instance` is refused while `viewModelLoaded` is false.
    - `types`, `members`
    - `watch` repeats a request every N ticks.
    - `quit`
  - The client is the same `GameMemReader`:
    - `eval`, `ptypes`, `members` and `probe '<json>'`.
    - `--samples n --every k` repeats a request every k ticks.
    - `--source probe --context tick` makes every native command read through the probe.
  - Measured costs:
    - A request in tick context costs one queue check per tick; with no request there is
      nothing else.
    - A tick-consistent copy of the whole unit array via probe, including base64 transport,
      took about 300 ms end to end. For large reads during measurements, use `--fields` or
      `struct` on single records.
- Queries confirmed to work in the 2026-11-14 run (Script Extender 2.14.4.0), as starting
  points:
  - `eval "GameUnitManagerAPI::Instance.GetAllAliveUnits()" --limit 20`
  - `eval "GameUnitManagerAPI::Instance.GetUnitManager().*" --depth 1` dereferences the native
    manager into a managed copy.
  - `eval "GameTimeManagerAPI::Instance.GetCurrentYear()"`, and `GetCurrentDay()` with
    `--samples 5 --every 20`.
  - `eval "GameData::Instance" --depth 1`
  - `eval "MainViewModel::viewModelLoaded"`
  - `ptypes SHCDESE.API.Game`
  - `members GameTimeManagerAPI --instance`
  - `players 1 --source probe --fields r_CurrentPopularity,r_TotalPeasants,r_ExistingPeasants`
- Unattended session without mouse or keyboard:
  - The setup used:
    - Install `GameStateProbe_Serp` and `AutoLoadSave_Serp` and set `RandomEvents_Serp` aside.
    - Start through `steam://rungameid/3024040`.
    - Every 5 s, poll `GameMemReader status` until `unitsTotal > 0` and the tick advances.
      Loading the save took less than 5 minutes.
  - Then run the queries, end the game with `probe '{"cmd":"quit"}' --context main`, save
    `LogOutput.log` and restore the plugin inventory.
  - The game exited on its own after `quit`, so the script did not need its fallback that
    stops the process.
- Open points:
  - Not yet checked against `r_CurrentPositionTileId`: whether `tile index = x +
    MapRowLookupTable[3·y]` holds for every row.
  - No load test with 10,000 units yet.
  - Neither tool has ever written game state. `quit` is the probe's only state-changing
    command.

## CrusaderArena comparison and collector recovery [mod integration]

The public CrusaderArena source at commit `72ee0c2eb1bab8a061af748b6286c03ddaf418c6`
checks the executable, engine, managed assembly and Mono before its reader runs.
All four expected hashes match the local installed images. The separate runtime
observations below are the project's dated single-player results on Ubuntu with Proton.
[Reader fingerprints](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/src/windows/probe.cpp#L123-L142) ·
[Runtime provenance](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/docs/status.md#L1-L10)

- On 2026-10-10 the collection count stopped at 334. The collector's recorded
  stack total was near the unsigned 64-bit limit, the next-collection threshold
  was approximately 3.1 × 10^18 bytes, and both GC disable flags were clear.
  The reader requested a full collection after detecting the stall. It took
  25 ms and subsequent automatic collections resumed. The same project reports
  16 stalls in 12 runs during its 21-run evaluation on 2026-10-11 through
  2026-10-13. Each showed the wrapped stack total and resumed collection after
  one forced collection. A deliberate manual-mode test was also able to reclaim
  heap memory with an explicit collection. [Live observations](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/docs/status.md#L43-L57) ·
  [Evaluation](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/docs/status.md#L437-L449)
- The reader calls the exported Mono collection routine on its attached reader
  thread after its snapshot attempts. A BepInEx main-thread callback and multiplayer
  timing need separate acceptance. The Wine thread-context bug can recur after
  collection resumes. [Collector watchdog](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/src/windows/gc_watchdog.hpp) ·
  [Reader call site](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/src/windows/adapter.cpp#L277-L315) ·
  [Wine bug 59333](https://bugs.winehq.org/show_bug.cgi?id=59333)

## Collector threshold in the installed Mono runtime [Vanilla facts]

Mono SHA-256 `6EF9F938FE54C1D4ED6958F892596A39721B488D4EBED1A54F1644ECB230216F`.
The addresses in this section are RVAs in that image, independently decoded with
Capstone from the installed PE sections.

- `mono_gc_collection_count` at `0x26E270` jumps to `0x4EB870`.
  `mono_gc_collect` at `0x26E210` increments its counter and jumps to
  `0x4EA880`, which calls the explicit full-collection path `0x4F9930`
  at `0x4EA8E0`. That path checks the disabled flag `0x74F304` at
  `0x4F9946`. The automatic allocation-threshold check is a separate path.
- The stack total is written at `0x4E07CE` and `0x4F2DCE` to `0x74F0A0`.
  The threshold calculation at `0x4FAD40` reads that total at `0x4FAD49`
  on its multi-thread branch. At `0x4F84DB` automatic collection calls
  the threshold calculation when the collection counter differs from the
  cached counter. It writes the resulting threshold to `0x74F3C0` at
  `0x4F84E3`, otherwise loading it at `0x4F84EC`. The automatic-disable
  flag at `0x74EB08` is checked at `0x4F850E` and the allocation test
  uses an unsigned comparison at `0x4F855D/0x4F8560`.
- A subsequent explicit collection can advance the counter and replace the
  stack observation, which allows the automatic path to recalculate its
  threshold. This matches the single-player evidence above. These globals
  are internal diagnostics for this PE image.

## Starting-goods HUD snapshot [Vanilla facts]

Managed `Assembly-CSharp.dll` SHA-256
`BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`.
In the [managed export](../managed/BC8B6A39/decompiled/OnScreenText.cs),
`OnScreenText.initOST` resets `lastStartingGoodsValues` to -1. In
`OnScreenText.updateOST`, the starting-goods entry with message 0 updates
indices 1-24 from `GameData.Instance.lastGameState.keep_storage` and resets
its static timer whenever an amount changes. The row text uses the same
snapshot, and rows are visible for positive amounts. This identifies the
list as a cached HUD view of pending goods in that path. The field can be
stale outside the update path or contain its initialization sentinel.
CrusaderArena separately recorded these rows persisting while storage was
full, then disappearing for the goods taken by a new stockpile.
[Starting-goods reader and observation](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/docs/reader.md#what-a-sample-contains)

## Indirect jumps and reference index coverage [Vanilla facts]

Static check on 2026-12-26 against the installed FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2 image. In generation gA47C2D5DE1CB the SQLite xrefs query by binary_hash and from_rva lacks computed jump edges for five of the six sites below. At 0x106C34 the index records all four distinct targets but the instruction facts omit the jump. Decode the indexed dword load, image-base addition and JMP RCX with Capstone 5.0.7. Read little-endian uint32 RVAs at the table, after applying the byte selector where present. The last two columns describe static data, without claiming every slot is reachable.

| JMP RVA | Base | Selector RVA and size | Table RVA | Target RVAs in slot order |
|---|---|---|---|---|
| 0x780CE | RDX | 0x79914, 405 bytes | 0x798F4 | 0x7820C, 0x780D0, 0x786F0, 0x78334, 0x7833C, 0x78519, 0x78309, 0x78586 |
| 0x9B401 | R12 | 0x9BA24, 94 bytes | 0x9BA1C | 0x9B403, 0x9B45F |
| 0x9B6DB | R12 | 0x9BA8C, 94 bytes | 0x9BA84 | 0x9B50F, 0x9B6DD |
| 0xACC04 | RBX | 0xACDFC, 39 bytes | 0xACDE8 | 0xACC06, 0xACC0D, 0xACC14, 0xACC1B, 0xACCC9 |
| 0x106C34 | R10 | direct index, unsigned upper bound 6 | 0x106D44 | 0x106C6D, 0x106C9F, 0x106CD1, 0x106D03, 0x106CD1, 0x106CD1, 0x106C6D |
| 0x190351 | RBP | direct index from R11D | 0x190498 | 0x190353, 0x190378, 0x19039B, 0x1903BE, 0x1903E1, 0x1903FD, 0x190415, 0x19042D, 0x190445, 0x19045D |

All four byte maps were read in full. Their maxima are 7, 1, 1 and 4. The ten contiguous code RVAs at 0x190498 are confirmed as data. Reachable values of R11D were not established here. The five sites other than 0x106C34 can be located in the instruction facts by decoding indirect jumps without recorded targets. Following additional control flow from PE entries and table targets also exposes 0x106C34. The evidence supplements the index for this image only.
