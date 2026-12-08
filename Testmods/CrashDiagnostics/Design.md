# CrashDiagnostics developer contract

This is a temporary diagnostic testmod, not a gameplay fix or a normal release.
The managed runtime is compiled only by `build.bat /devdiag /nopause /noinstall`.
An ordinary build has no active native capture, subscriptions or collector launch.
The driver defaults to no installation and references the verified published
APIShared SDK declared in the manifest and selected from main. It does not rebuild
that SDK or the modpack.

## Lifetime and ownership

The static managed runtime owns public APIShared observers, the LibraryLoaded
subscriber and static render/quitting callbacks. Startup destruction of the plugin
component is not shutdown. Published native handlers, callbacks and executable DLL
storage live until process exit. No game instruction is patched, no gameplay state
is written and no network or save payload is registered. Engine observers record
fixed numeric markers; formatting, hashing and file work are outside that path.

The native library starts a hidden collector and creates a file-backed shared
mapping. The collector opens the game by PID and verifies its creation FILETIME
against the mapping; PID reuse never authorizes attaching to a different process.
The initial native handshake is bounded. Later exception observations do not wait
for the collector, perform filesystem I/O, call managed/Mono code or use DbgHelp.

## ABI and on-disk format

`native/Protocol.h` is the authoritative little-endian Windows x64 ABI v1.
The standalone production testhost's `--layout` emits the compiled sizes/offsets.
Changes to these layouts require a format version change and parser updates.

- `CD_GetAbiVersion`: must equal the managed consumer's supported version.
- `CD_Initialize`: session directory, collector executable, BepInEx log,
  Unity Player log and existing extender crash directory (UTF-16).
- `CD_RegisterImage`: image base, image size, UTF-8 name and disk SHA-256.
- `CD_PublishContext`: bounded UTF-8 mission context JSON.
- `CD_RecordEvent`: kind plus three Int64 values; no per-call string formatting.
- `CD_MarkShutdown`: genuine managed shutdown observation only.
- `CD_GetStatus`: active VEH, live ready collector, Mono profiler and initial-scan
  completion flags. Raw capture can remain available after collector failure.
- `CD_Bootstrap`: bounded initial Mono-code lookup from the normal Unity callback;
  never from an exception handler and never forces compilation or method execution.

The shared file contains a fixed header, a 4096-entry trail ring, an 8192-entry
code-map ring and sixteen 1 MiB exception slots. Records publish a matching
sequence/commit pair after copying. Readers check the pair before and after reading;
partial records and overwritten generations are not interpreted as complete data.
Code-map and trail journals preserve additional observed history within their limits.
New code-map journals use `CDMAPS2`/version2/width0 followed by a 64-byte
numeric/length header and exact UTF-8 name/image/hash bytes per record; native
shared-memory ABI1 and fixed-width trail journals are unchanged. The analyzer also
reads historical fixed-width MAPS1 captures. Malformed optional journals are marked
unavailable without discarding independently valid emergency captures.
The code-map journal reserves 32 MiB for method names/images/lifetime invalidations
and 8 MiB for generic buffers/chunk creation (40 MiB total). The trail journal
retains the current and previous 4 MiB segments without resetting its sequence cursor.
Saturating the generic bucket does not stop method-name capture.
Policy omissions and actual producer/ring gaps are reported separately.

An exception slot contains the original EXCEPTION_RECORD and CONTEXT, a copied
mission-context snapshot, typed memory-range descriptors and raw copied bytes.
Only `payloadBytes`, committed range counts and validated offsets are meaningful.
Stack-code candidates are pointer heuristics, never a proven stack unwind.

Address resolution must consider capture time, map publication time, sequence,
method-free and code-chunk lifetime records. A code owner is not a cause. Disk hashes
and earlier/live section hashes are distinct evidence. Never apply current native
baseline RVAs to a foreign DLL hash; unknown identities retain raw addresses.

## Diagnostic limits

Native events are first-chance observations. Subsequent activity and process exit
are separate evidence. Missing clean shutdown alone cannot prove a fatal exception.
The context is copied during the handler and is not an atomic whole-engine snapshot.
Bootstrap scans have incomplete coverage (including tiny old functions); unknown
methods remain unknown. JIT callbacks use an independent modern profiler handle,
not legacy/global replacement, method instrumentation or sampling.
Profiling is restricted to the actually tested Unity Mono binary SHA-256
`6ef9f938fe54c1d4ed6958f892596a39721b488d4ebed1a54f1644ecb230216f`.
Unknown runtime hashes keep raw capture but skip optional Mono inspection. Updating
this gate requires actual runtime/ABI tests; changing a hash to pass a check is not
validation. Chunk-destruction records carry independently tracked known spans;
unknown spans conservatively invalidate older generated-code names in the analyzer.

The session is limited to 128 MiB, with root admission reserving that maximum per
session against 512 MiB. No automatic deletion of old failure evidence. Every ring,
list, file, payload and archive limit has an explicit incomplete/capped diagnostic.
Collector log capture keeps recent bounded segments. Complete heaps and saves are
not collected. OS power loss, fail-fast, exhausted stacks and collector failure may
prevent complete evidence; generic native capture does not promise those cases.

The collector separately retains the BepInEx startup header, plug-in load lines
and Script Extender dynamic registration lines. This bounded evidence only includes
observed registrations and cannot establish that all packet types were registered.

The Linux starter monitors the verified game process outside Wine and requests
launch through the existing Steam client. It samples /proc and the verified
Steam cgroup v2 scope. Speicher-aktuell.jsonl is chronological and uses KiB and
Unix UTC seconds. Speicher-Verlauf.jsonl records window extrema. The file
memory.journal is the preallocated recovery source. Its fixed slots hold padded
JSON records. Offsets are defined in launcher/memory.go. Empty slots contain
zero bytes, and the current range is also written before archive creation.
The first, largest and latest growth observations have independent slots.

The Linux archive budgets reserve 16 MiB for the journal and keep optional
attachments within 8 MiB. The final archive and its temporary file are each
capped at 32 MiB. The live archive is capped at 16 MiB. The two owned directories
under the Linux data directory are reused, preserving the newest completed
archive and any newer unexported recording. If both slots are needed for this
evidence, the starter opens the newer folder and asks the player to move it
before the next diagnosis. Legacy directories are outside this rotation.
The launcher reserves space before starting and leaves 128 MiB available.
Game log tails and Linux evidence have separate space from native dumps.
The bounded final archive is written atomically. A failed export retains the journal.
Systemd's journal, kernel messages, and coredump metadata are independent
evidence. Process disappearance alone does not establish a crash or exit code.

The versioned Linux starter carries and replaces its own DLLs. It hands the
Wine runtime a short-lived, single-use protocol token before starting Steam.
The files must echo that token before they are checkpointed in the run folder.
A normal Steam start has no token and the Wine capture stays dormant.
The managed runtime takes Mono, Unity, GC and activity measurements on the
static render callback every five seconds. It reuses one 1 MiB file. Its first
record scopes the file to the run token, Windows PID and start time.
The remaining 2047 padded CSV records are circular. Order them by UTC when
reading a wrapped file. AIV, Coop draft and save/load ownership counters are
optional read-only measurements from the testmod. A value of -1 means the
measurement was unavailable. The legacy dispatcher column is always -1 because
observing the queue count can preserve dequeued references on Unity Mono.
GC mode changes and their managed stacks are recorded in a 256 KiB journal.
The matching Unity Mono build supports native GC events and byte-sampled
managed allocation stacks in a fixed journal. First, strongest and latest
growth windows survive rotation. Sample counts and object sizes show allocation
paths. Proving retained references requires separate evidence.
Linux ZIPs include source availability and recovery status. A later starter
invocation can finish an interrupted export without starting another game.
The launcher saves the newest complete APIShared mission-start settings block
as `modsettings.log` in the run folder and ZIP. It matches the declared row
count and session, keeps a previous complete block while a newer one is
unfinished, and needs at most 1 MiB for the saved block plus an atomic copy.
The Windows native-capture collector has independent disk budgets. Diagnosis
requires no debugger attach, elevated access or Steam configuration changes.

## Validation and packaging

`tests/Run-Tests.ps1` exercises the actual DLL/collector in separate processes:
handled/unhandled AV, inaccessible pages, competing VEH, concurrency, ring wrap,
collector loss and an actual Unity Mono method. No fault is injected into the game.
The developer analyzer and adversarial format tests live under `tools/`.
Normal/diagnostic assemblies are separately inspected using Mono.Cecil.

In-game `startup`/`smoke`/`load` scenarios require an explicit run request consumed
through the public APIShared automation API. No request means no automation.
Use the existing transactional InGameTest runner; restore the original installation
and settings afterward. Real Proton and asymmetric host/client acceptance must be
recorded separately; Windows success is not a Proton or multiplayer result.

The Windows ZIP contains the testmod and its native collector. The Linux archive
contains the executable starter with embedded DLLs and the short start guide.
Neither package ships replacement main mods, APIShared or Script Extender.
Build provenance and compact validation results are in `obj/build.json` and
`obj/tests.json`; an unsuccessful build is not current success proof.
