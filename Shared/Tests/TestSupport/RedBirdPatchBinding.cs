using System;
using System.Reflection;
using System.Runtime.InteropServices;
using RedBird.Core.Memory;

// Test-only workaround for a RedBird deadlock (Findings/RedBird-ThreadPatchScope-Deadlock.md, 1.6.0;
// unchanged for the net48 build in 1.7.0): NativeDetour.Enable() with SuspendThreadsDuringPatch suspends
// every other thread and only then calls VirtualProtect/ResumeThread/GetThreadContext for the first time.
// The CLR creates those marshalling stubs lazily and allocates from the process heap, so a suspended peer
// holding the heap lock (e.g. the finalizer in RtlFreeHeap) deadlocks the first Enable() of the process.
// Binding the stubs beforehand removes that hazard; the published patch is unchanged.
internal static class RedBirdPatchBinding
{
    private const string ImportType = "RedBird.Core.Memory.ThreadPatchScope+WindowsThreadMethods";

    // Call once before the first suspending Enable()/Commit in the process.
    internal static void PrelinkThreadPatchImports()
    {
        Type imports = typeof(CodePatch).Assembly.GetType(ImportType);
        if (imports == null)
        {
            // RedBird internals changed: recheck the finding instead of failing unrelated tests.
            Console.WriteLine("WARN: " + ImportType + " not found; RedBird thread-patch prelink skipped.");
            return;
        }
        // Marshal.PrelinkAll visits only public methods; these imports are internal.
        foreach (MethodInfo method in imports.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            Marshal.Prelink(method);
    }
}
