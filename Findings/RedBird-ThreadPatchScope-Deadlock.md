# RedBird: Deadlock in `NativeDetour.Enable()` mit Thread-Suspendierung

Stand: 11.12.2026, geprüft an RedBird 1.6.0 (`1.6.0+3e30d592b2204526e0c344835710decd6900ba77`, `net48`-Build aus `BepInEx\plugins\000shcdese`) und am Quelltext von v1.7.0 (GitLab, Tag `v1.7.0`, 10.12.2026). Bei jedem RedBird-Update erneut prüfen. Englischer Meldungsentwurf: [RedBird-ThreadPatchScope-Deadlock-Issue-Draft.md](RedBird-ThreadPatchScope-Deadlock-Issue-Draft.md) (nicht eingereicht).

## Befund (bestätigt)

`RedBird.Core.Memory.ThreadPatchScope.ApplyCritical` (Windows-Pfad von `NativeDetour<T>.Enable()`/`Disable()` bei `NativeDetourOptions.SuspendThreadsDuringPatch = true`, Standard unter Windows und bei `NativeDetourBackend.Instance`) suspendiert alle anderen Threads und ruft erst danach P/Invokes aus `ThreadPatchScope.WindowsThreadMethods` zum ersten Mal auf: `GetThreadContext` nach dem ersten suspendierten Thread, `VirtualProtect` und `ResumeThread` nach allen; `GetLastError`, `GetExitCodeThread`, `SetThreadContext` nur auf selteneren Pfaden. Die Laufzeit bindet einen P/Invoke beim ersten Aufruf (Prestub, IL-Stub-Erzeugung, Allokation auf dem Prozessheap, ggf. JIT und Exportauflösung). Hält ein suspendierter Thread dabei die Heap-Sperre, blockiert der patchende Thread für immer, und alle anderen bleiben suspendiert.

- Dump (FriendlyMoatMovement.Tests, 8/8 Hänger gleich): Patch-Thread in `ThePreStub` → `PInvoke::CreateCLRToNativeILStub` → `RtlAllocateHeap` → `RtlEnterCriticalSection`; Besitzer der Heap-Sperre ist der suspendierte .NET-Finalizer in `RtlFreeHeap` (`Marshal.FreeHGlobal` aus `System.Reflection.Metadata`). 11 von 29 Läufen hingen.
- Minimal-Repro [tests/RedBirdThreadPatchRepro](tests/RedBirdThreadPatchRepro) (`RbRepro none|prelink [Heap-Threads]`, ein Prozess je Lauf mit Timeout; für .NET Framework `TargetFramework` auf `net481` setzen; eigener nativer Funktionsrumpf, Hintergrundthreads mit `AllocHGlobal`/`FreeHGlobal` 32–256 KiB, ein Prozess je Lauf, .NET 10): siehe Tabelle unten. Der Stapel des Hängers ist identisch (`PrestubMethodFrame: WindowsThreadMethods.VirtualProtect`; .NET Framework: `clr!CreateNDirectStubWorker` → `RtlAllocateHeap`).
- Gegenprobe: `Marshal.Prelink` für jede Methode von `WindowsThreadMethods` vor dem ersten `Enable()` beseitigt den Hänger. `Marshal.PrelinkAll(type)` genügt nicht: es besucht nur öffentliche Methoden, die Importe sind `internal` (3 von 15 Läufen hingen weiter im `VirtualProtect`-Prestub).
- v1.7.0: Die Importe tragen unter `NET5_0_OR_GREATER` zusätzlich `[SuppressGCTransition]`; ein Vorbinden vor der Suspendierung gibt es weiterhin nicht. Der `net48`-Build (den Mono im Spiel lädt) ist darin unverändert.

| Variante (Repro) | Läufe | Hänger |
|---|---|---|
| ohne Vorbinden, 8 Heap-Threads, .NET 10 | 40 | 35 |
| ohne Vorbinden, 8 Heap-Threads, .NET Framework 4.8.1 | 15 | 3 |
| `Marshal.Prelink` je Methode, 4 Heap-Threads, .NET 10 | 40 | 0 |
| `Marshal.Prelink` je Methode, 8 Heap-Threads, .NET 10 | 40 | 0 |
| `Marshal.Prelink` je Methode, 8 Heap-Threads, .NET Framework 4.8.1 | 40 | 0 |

Weitere Gefahren im Suspendierungsfenster, **nicht nachgewiesen**: (1) CoreCLR: Rückkehr aus einem P/Invoke, während ein suspendierter Thread gerade eine GC-Suspendierung begonnen hat; RedBird verringert das mit `GC.TryStartNoGCRegion`. (2) Mono: dort wirft `TryStartNoGCRegion` `NotImplementedException` (installierte `mscorlib.dll`: `StartNoGCRegionWorker` → `throw new NotImplementedException()`), RedBird läuft dann ohne No-GC-Bereich. Mono erzeugt den Managed-to-Native-Wrapper nach bisherigem Verständnis beim ersten Aufruf (JIT-/Loader-Sperren, `malloc`; nicht lokal belegt); ob `Marshal.Prelink` (in Unity-Mono ein `InternalCall`) den Wrapper bereits erzeugt, ist nicht geprüft.

## Laufzeiten

- **Tests (CoreCLR .NET 10 bzw. .NET Framework 4.8.1):** real; nachgewiesen in `Pathfinding/tests/FriendlyMoatMovement.Tests` (dort seit `ede9b360f` ohne Suspendierung). `Shared/Tests/AuditedEntryDetour.Tests` (100/100) und `Shared/Tests/NativePatchGuard.Tests` (100/100) hingen im Bestand nicht.
- **Spiel (Unity 2021.3.45f2, `MonoBleedingEdge` `mono-2.0-bdwgc.dll`):** derselbe Mechanismus gilt grundsätzlich (erstes Binden nach der Suspendierung, kein No-GC-Bereich); nicht im Spiel reproduziert. Kritisch ist nur das **erste** suspendierende `Enable()` je Prozess (danach sind die Stubs gebunden; Restgefahr auf Fehlerpfaden und beim ersten `SetThreadContext`). Der Script Extender patcht selbst ohne Suspendierung (`DetourManager`), setzt aber `NativeDetourBackend.Instance` (mit Suspendierung) als Standard. Bei installiertem BugfixesAndQoL findet das erste suspendierende `Enable()` beim Spielstart im `LibraryLoaded`-Handler statt (`AuditedEntryDetour` nutzt immer `NativeDetourBackend.Instance`); ohne solche Startinstallationen erst beim ersten späten Hook (z. B. ExtraFeatures-Marktpreise über APIShared beim ersten Missionsstart, Pathfinding `DrawbridgeDeckClosure` bei Einstellungswechsel). Ein Hänger dort friert das Spiel vollständig ein.

## Gegenmaßnahmen (Stand 11.12.2026)

- **Tests:** suspendierende Testprozesse binden die Importe vor dem ersten `Enable()` mit `Shared/Tests/TestSupport/RedBirdPatchBinding.cs` (eingebunden in `Shared/Tests/AuditedEntryDetour.Tests` und `Shared/Tests/NativePatchGuard.Tests`) oder patchen ohne Suspendierung, wenn nur der eigene Thread das Ziel ausführt (`FriendlyMoatMovement.Tests`, `ede9b360f`).
- **Laufzeit (nur Vorschlag, nicht umgesetzt):** einmal je Prozess vor dem ersten suspendierenden `Enable()` dieselben Importe binden und zusätzlich je einmal harmlos aufrufen (für Mono, dessen Wrapper vermutlich erst beim ersten Aufruf entsteht; ungeprüft): in APIShared beim Öffnen von `NativeStartupPatchWindow`, in Shared vor `AuditedEntryDetour.Publish`. Wirkung auf Mono vorher im Spiel prüfen.

## Meldeweg

RedBird: https://gitlab.com/Rawra/redbird (öffentlich, LGPL-3.0-or-later, Autor Viktor Legodzinski/„Rawra“). Das ist derselbe Autor wie Script Extender und Fixes-Mod, für die [external-components.md](../AGENTS/external-components.md) keine Autorenreports vorsieht; RedBird ist dort nicht genannt. Ob gemeldet wird, entscheidet der Nutzer.
