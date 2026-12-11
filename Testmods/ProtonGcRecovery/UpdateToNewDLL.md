# Proton GC Recovery

The test mod observes Unity Mono on Linux via Wine's `wine_get_host_version` export.
The host name must be `Linux`. Native Windows and other Wine hosts do not subscribe
to Unity events. The mod uses a local BepInEx plugin manifest with `NetworkMode=0`.

The installed `mono-2.0-bdwgc.dll` with SHA-256
`6EF9F938FE54C1D4ED6958F892596A39721B488D4EBED1A54F1644ECB230216F`
has the stack total at RVA `0x74F0A0`, automatic collection threshold at
`0x74F3C0`, collector-disabled flag at `0x74F304` and automatic-disabled flag
at `0x74EB08`. Their producers and consumers are documented in the
[Mono audit](../../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/RUNTIME_STATE_ACCESS.md#collector-threshold-in-the-installed-mono-runtime-vanilla-facts).
The main-thread sampler verifies the loaded module's disk file before using these
read-only RVAs. On a changed DLL, confirm the four fields and explicit collection
path before accepting its hash. Unknown images remain inactive.

The recovery requires 20 seconds without a GC and at least 64 MiB of heap
growth, plus a wrapped stack total and a threshold of at least 1 PiB. Both
disable flags must be clear. A full `GC.Collect()` uses the ordinary Mono
collection path. There is one attempt until a later collection is observed, with
a 60-second minimum between attempts. The collector's own call and later GC
progress are logged separately. The process can resume normal operation even if
Mono retains the freed memory for reuse. The log reports used heap bytes.

`GC_RECOVERY_NOT_CONFIRMED` means the automatic collection counter had not moved
again after 30 seconds. The local overlay asks the player to end the game normally.
It does not pause the game or send network traffic.
