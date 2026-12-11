using RedBird.Abstractions.Hooks;

namespace BugfixesAndQoL
{
    // Detour backend selection by installation phase (startup cost, BFQoLPerformace.md).
    // InitialLibraryLoad is true only while BugfixesAndQoLPlugin.OnCrusaderLibraryLoaded runs on the
    // Unity main thread (Shared.StartupPatchWindow, which the shared AuditedEntryDetour uses as well):
    // the native library has just loaded and no simulation, AI or pathing code has run yet. In that
    // window the same NativeX64 options are used without suspending all process threads around every
    // patch (RedBird ThreadPatchScope: no-GC region, system thread snapshot, suspend/resume; measured
    // ~60 ms per detour; its first suspending patch can also deadlock, Findings/RedBird-ThreadPatchScope-
    // Deadlock.md). The Script Extender installs its own detours the same way at this point
    // (DetourManager: SuspendThreadsDuringPatch = false), and BugfixesAndQoL context hooks already write
    // their patches directly. Detours installed later (e.g. a setting change in a running game) keep
    // the given backend including thread suspension; backends that are not NativeX64 are never changed.
    internal static class HookInstallPhase
    {
        // Another thread that installs a hook while the window is open keeps thread suspension.
        internal static bool InitialLibraryLoad => Shared.StartupPatchWindow.IsOpen;

        internal static IHookBackend Backend(IHookBackend backend = null) => Shared.StartupPatchWindow.Backend(backend);
    }
}
