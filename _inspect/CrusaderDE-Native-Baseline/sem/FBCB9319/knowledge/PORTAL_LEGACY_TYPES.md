# Portal classes 5 and 7: handlers, allocation and restore [Scope: Vanilla]

Static audit, 2026-12-13. Canonical installed CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT and the selected semantic dataset. Addresses are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed table values, decoded bodies, creation call arguments and migration/copy branches. No game execution or runtime acceptance.

## Evidence and bounds

Primary Binary Ninja captures: [portal-lifetime-phase-evidence.json](../binja/portal-lifetime-phase-evidence.json). Where Binary Ninja/Ghidra did not discover functions at `0xD81F0` and `0xD83B0`, the complete raw 419/204-byte captures independently match the canonical PE and decode through their terminal RET without gaps. They are called indirectly by the table; function-discovery absence is not evidence that the bodies are stubs. [Canonical crosscheck](../binja/portal-legacy-types-crosscheck.json) pins those bodies, table, bounded functions, migration branch and direct allocator call contexts.

Existing context: [PORTAL_TABLE.md](PORTAL_TABLE.md), especially portal layout, native map records, descriptors and refresh timing. Ghidra `function`/`callers` queries and read-only indexed xrefs were examined for allocator, migration and record-copy paths. No new semantic Ghidra functions, metadata or mod hooks were installed. This bounded audit does not prove that every possible computed alias, external writer, original-game history or malformed save has been excluded. In particular, **no claim of legacy-only, dead or never-reachable behavior** follows from absence of another ordinary creator.

## Actual handler table [Vanilla facts]

The QWORD table starts at image `0x3125D0`; index is the stored Int32 portal type. `0xF4540` calls that selected handler for every active record before the shared postprocessing/cleanup. Its canonical first nine pointers are:

| Type | Handler RVA | Actual body |
|---:|---|---|
| 0 | `0xD7D40` | `RET 0` stub |
| 1 | `0xD7D50` | Existing installed-ladder handler |
| 2 | `0xD7E80` | `RET 0` stub |
| 3 | `0xD7E90` | Existing large-gatehouse handler |
| 4 | `0xD8040` | Existing small-gatehouse handler |
| 5 | `0xD81F0` | **419-byte building-based refresh**, not a stub |
| 6 | `0xD83A0` | `RET 0` stub |
| 7 | `0xD83B0` | **204-byte building-based refresh**, not a stub |
| 8 | `0xD8480` | `RET 0` stub |

Here `RET 0` denotes a return instruction with zero stack adjustment, not a promised integer return value of zero.

This corrects the earlier broad statement that slots other than 1/3/4/5 are ret stubs. Class7 has a real body. Current source vocabulary does not name these classes semantically; geometry alone does not establish a current supported building type or creator.

## Class5 immediate refresh, 0xD81F0 [Vanilla facts]

The body obtains the current refresh slot from global `0x905BE4`, uses portal stride `0x204`, reads the record's building ID and derives that building's raw stride-`0x32C` record. Field offsets below are manager-relative offsets plus slot*stride, as in PORTAL_TABLE; they are not public SDK field offsets.

- It writes the current portal slot into building WORD image `0x64CCEDE + building*0x32C`, then compares the stored identity snapshot portal `+0x2038` against building GlobalId at image `0x64CCCE4 + building*0x32C`. A mismatch clears portal state DWORD `+0x2024`; the body still continues its remaining refresh writes before the caller's cleanup.
- It refreshes owner DWORD `+0x2208` from sign-extended building owner and sets enabled DWORD `+0x203C` to whether the building byte image `0x64CCEAE + building*0x32C` differs from2.
- Axis DWORD portal `+0x21F4 == 2`: endpoint A=(buildingX+3, buildingY+1), B=(buildingX-1, buildingY+1).
- Axis==0: A=(buildingX+1, buildingY+3), B=(buildingX+1, buildingY-1). Other axis values skip these coordinate writes and continue using stored endpoints.
- It rebuilds endpoint packed tile IDs, reads their signed WORD PCLs into portal `+0x2058/+0x205C`, and refreshes centre PCL `+0x220C` from building footprint coordinate (X+1,Y+1).

This is gate-like 3x3 geometry relative to the stored building origin. There is no building-type check in this body, and no ordinary allocator call supplying class5 was identified in the bounded current-image call inventory. Calling it a specific present-day gatehouse or proving that only old saves can supply it would exceed the evidence.

## Class7 immediate refresh, 0xD83B0 [Vanilla facts]

The body uses the same global refresh slot and building reference/identity snapshot. On GlobalId mismatch it clears state, then continues its remaining writes; shared `0xF4540` cleanup can subsequently wipe the record.

It sets enabled DWORD `+0x203C = 1`, copies existing entry X (`+0x2040`) into exit X (`+0x204C`), and sets exit Y (`+0x2050`) to existing entry Y (`+0x2044`) minus2. It recomputes exit packed tile ID (`+0x2054`), refreshes signed endpoint PCLs A/B (`+0x2058/+0x205C`), and writes centre PCL (`+0x220C`) = -1.

Unlike class5, this body does not refresh the owner or derive entry X/Y from current building coordinates, and does not write the building's portal-link WORD. These differences are confirmed stores/absent stores within the complete body, not a reconstruction of its historical gameplay purpose. No new ordinary class7 allocator caller was identified.

## Ordinary allocation callers and false indirect evidence [Vanilla facts]

`0xD8510` takes manager RCX, type EDX, building R8D, unit R9D and an additional orientation argument. Its allocation and identity snapshot contract remains as documented in PORTAL_TABLE. It can store the supplied type; its own orientation branch explicitly handles types3,4,5,6. That branch supports a class5 record layout but is not proof of an executing creator supplying5.

The indexed direct-call inventory has three real call sites, checked against canonical instructions and their enclosing Ghidra bodies:

| Caller | CALL site | Supplied class / entity |
|---|---|---|
| `0x74080` | `0x741FE` | 4 / building, unit0 |
| `0x74240` | `0x743BE` | 3 / building, unit0 |
| `0x1950B0` | `0x1950F8` | 1 / unit, building0 |

The extra data xref from `0x88F4A20` is in PE **.pdata**, containing the RUNTIME_FUNCTION tuple start `0xD8510`, end `0xD86E8` and unwind-info RVA. It is not a callable function-pointer entry or another creator. No indirect caller is established by that xref. This is a bounded current-image inventory, not a universal proof against arbitrary computed targets.

## Version migration removes6/7, preserves5 [Vanilla facts]

`0xE32F0` scans slots1..199, stride `0x204`. For an active state, it clears the entire record through `0xDE090` when the stored type equals6 or7. It has no matching clear for5 and performs no 5-to-other-type or 7-to-other-type conversion.

The only direct code caller is `0xD3380` at `0xD3439`. This broader version migration routine returns when its old/current version arguments are equal, and reaches this specific cleanup only when the old version is **signed <144** (`CMP EBX,0x90; JGE skip` at `0xD342A`). Its caller `0x71670` passes globals `0x32DC084` and `0x32DC080` as old/current versions.

Therefore class7 is not unconditionally deleted on every load. The rule is a bounded old-version cleanup; current-version records do not take this migration branch. Class5 survives this particular migration check. Survival here does not alone guarantee eventual validity: subsequent refresh still checks identity and recomputes fields.

## Archives and whole-record repair are separate origins [Vanilla facts]

The existing save descriptor at image `0x3371E0` stores portal records from image `0x60AF684`, archive ID1031, decoded length `0x19320` =200*`0x204`. This establishes a persisted table including type and identity fields. Together with the version-specific migration above, it prevents inferring that an unlisted allocation type cannot re-enter from saved state. It does not prove that a shipped current map actually contains class5/7.

A separate whole-record transfer exists at `0x18290` (202 bytes), referenced by a pointer at `0x2C7CB8` in the native operation table. It transfers a four-byte slot identifier and then the entire `0x204`-byte record at `0x60AF684 + slot*0x204` through `0x1F5F0`; there is no class filter or migration call in this body. It selects direction flag0 when global `0x85F8FEC == 1` (and resets that global); for `0x85F8FEC == 0` with `0x8574CC0 == 0` it selects flag1; other shown states return without the record copy.

Copy direction is independently closed through `0x1F5F0 -> 0x7140 -> 0x1A8EE0`: flag0 copies record into transfer buffer, nonzero flag copies transfer buffer into record. `0x7140` forwards source, destination and signed length to the memory-copy routine. Thus the repair/transfer path can materialize already supplied class5/7 bytes without calling `0xD8510`, subject to its enclosing transfer protocol and normal later refresh. This does not claim that normal networking manufactures those classes or independently audits every protocol admission/bounds rule.

The other table-base xref at `0x22020` is a checksum reader: it iterates200 records and hashes each `0x204`-byte block through `0x78E0`, accumulating per-record and total checksums. It is not another allocator or type writer.

## Resolved and remaining questions [Vanilla facts]

Resolved: class7 has a real handler; class5 and7 have concrete refresh contracts; the allocator's extra data xref is unwind metadata; class6/7 cleanup is version-gated, not universal; archive/whole-record transfer origins differ from ordinary allocation.

Remaining: current ordinary gameplay origin of class5/7, their original historical building meanings, actual frequency in shipped/current saves, and any unmodelled computed alias writer. The evidence supports **no ordinary creator found among the three confirmed current allocator callers**, rather than a legacy-only or unreachable classification.

## Historical images and local archive census, 2026-12-13 [Vanilla facts]

This follow-up distinguishes three actual images; HD addresses in this section are **absolute VAs**, while DE addresses are **RVAs**. No RVA is carried across hashes by arithmetic alone. [Historical/HD crosscheck](../binja/portal-legacy-history-crosscheck.json) pins the native code, tables, arguments and source files.

| Image | SHA-256 | Table / class5 / class7 |
|---|---|---|
| Current DE | `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` | RVAs `0x3125D0` / `0xD81F0` / `0xD83B0` |
| Available older DE | `17F8DD4A92FF6125BD6A3A70ABC80C727682E489696C218D146A7EA6D2F88BF4` | RVAs `0x310570` / `0xD7400` (419B) / `0xD75C0` (204B) |
| Available HD archived program, x86 base `0x00400000` | `3BB0A8C1E72331B3A30A5AA93ED94BECA0081B476B04C1960E26D5B45387AC5A` | VAs `0x00B3907C` / `0x004A50E0` (328B) / `0x004A5230` (157B) |

Both earlier images already contain real handlers for 5 and 7. Thus these are not newly introduced current-DE stubs. The older DE updater RVA `0xF36B0` dispatches through its own table; its allocator is `0xD7720`, and migration `0xE24A0` already removes active classes6/7. Its three known allocator callsites are `0x7346E` (creator `0x732F0`, class4), `0x7362E` (creator `0x734B0`, class3), and `0x1940B8` (creator `0x194070`, class1). The old Ghidra export/call inventory and [old-DE Binary Ninja evidence](../binja/portal-legacy-historical-evidence.json) are version-bound separately from the current image.

### HD archive export and concrete creator arguments

The existing local `Stronghold Crusader.exe.gzf` contains an annotated Ghidra Program, not just documentation. It was imported into a new temporary project using `-noanalysis`; its retained OriginalFileBytes were exported only to a temporary workspace EXE. The exported 8376320 bytes hash exactly to the Program's recorded executable SHA-256 above. The original archive was only read. [Export metadata](../binja/portal-legacy-hd-extraction.json) and the small reproducible [ExtractHDFacts.java](../binja/ExtractHDFacts.java) preserve this provenance. The temporary EXE/project were removed after evidence collection; the EXE was never run.

The annotated HD program's existing references to allocator VA `0x004A9510` have three code callers. Their actual x86 stack arguments, independently present in Binary Ninja raw reads and canonical Capstone decoding, are:

| Archived creator name / HD VA | Actual CALL VA | Type argument |
|---|---|---:|
| `placeGatehouseSmall` / `0x00507420` | `0x0050753F` | `PUSH 4` |
| `placeGatehouseLarge` / `0x00507560` | `0x0050767F` | `PUSH 3` |
| `updateLogicAndClimbData` / `0x00530720` | `0x0053074C` | `PUSH 1` |

The creator names are attributed Ghidra annotations; the constants and calls are instruction facts. This also prevents using the catalog's informal allocator parameter comment ("small has 3, large 4") as an authoritative class naming: its actual call arguments show the opposite pairing for the two named constructors.

[HD Binary Ninja evidence](../binja/portal-legacy-hd-evidence.json) contains eight successful raw reads (table, handlers, allocator/updater and creator contexts), all byte-identical to the hash-identified exported PE. **Its seven function-info/decompile/disassembly requests remained `function_not_found`, including a short readiness retry. No successful HD Binary Ninja decompilation is claimed.** HD branch/caller claims here use those actual raw bytes, canonical decoding and the pre-existing Ghidra references, not a fictional recovered function object.

The HD annotations name the two handlers only `UpdateLadderManState05` and `UpdateLadderManState07`. Local HD struct documentation names the shared 516-byte shape `ClimbData[200]`; sourcehold's section1031 parser independently expects 103200 bytes. None supplies a semantic building name for classes5/7. HD building enum entries47/48 (Main wood/Postern gate), UCP's same building-name list and its responsive-gate patches do not connect either portal class to a creator; geometry or these unrelated names alone are insufficient evidence. No class5/7 creator was found in the known allocator-call inventories of HD, older DE or current DE; computed aliases/external writers remain outside that bounded absence claim.

### Reproducible local map/save census

[inspect_portal_legacy_maps.py](../binja/inspect_portal_legacy_maps.py) performs only directory inspection and targeted section1031 decompression, never a game call or input-file rewrite. Its [hash-bound corpus manifest](../binja/portal-legacy-map-corpus.json) records every accepted content hash/path alias and source parser/schema identities. The roots are user DE Maps/Saves, shipped DE StreamingAssets/Maps, local HD-source/UCP maps, and workspace `.map/.sav/.msv` files.

At this scan: 7324 paths considered; 6031 skipped by the initial header filter because their header was not a recognized/supported container form; 848 distinct plausible container contents after hash deduplication (445 additional aliases); 848 section1031 tables decoded; **zero unresolved parse errors in those decoded containers**; and **zero active class5/7 records in those 848 decoded sections**. The 6031 header-skipped files were not section-decoded, so this audit does not declare them universally non-map files or include them in its negative record finding. Across those distinct snapshots, active record counts were class1:6, class3:141, class4:838; these are per-snapshot record counts, not a deduplicated live-world entity census. The known `test_pathfinding.map` content hash `DA4DE68F9C19EE3577A19C3F29217362CD46F8183A06329FA67BAAB0ECECC6FB` positively contains its five class1 records, corroborating the intended record layout.

The earlier preliminary limitations were resolved offline rather than silently ignored: the older Python parser nests preamble advancement under nonzero preceding blocks, assumes only100/150-slot directories, and treats the third directory DWORD as a fixed magic. The existing unified KSY instead defines six independent length-prefixed preamble blocks, optional restart data,100/150/200 slots, and a format-version DWORD. The project-local census implements that documented read contract and reuses only the existing PKWARE decoder. The original parser/schema files were not edited. The initially excluded 579 paths therefore are not an outstanding format boundary in the completed census; its final manifest has zero errors.

### Remaining genuine boundary

The available earlier native images and local corpus establish persistence of real class5/7 handlers, but neither a supported ordinary creator, a semantic historical name, nor a real active class5/7 map/save instance. Extending that conclusion requires another concrete original source/binary or a real record not present in this inspected corpus; manufacturing such a record would test a constructed state rather than discover historical meaning. No ingame test is warranted solely to replace the missing historical evidence. A later real occurrence can justify the separately conditional portal restore/traversal test; no game was launched here.
