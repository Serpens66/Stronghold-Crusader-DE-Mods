# DRAFT (not submitted) - Windows: NativeDetour.Enable() can deadlock because P/Invokes are bound while peer threads are suspended

Target: https://gitlab.com/Rawra/redbird/-/issues (draft prepared 2026-12-11, not submitted; the user decides whether and where to report)

## Summary

On Windows, `ThreadPatchScope.ApplyCritical` (used by `NativeDetour<T>.Enable()`/`Disable()` when
`NativeDetourOptions.SuspendThreadsDuringPatch` is `true`, the default on Windows) suspends every other
thread first and only then calls several P/Invokes of `ThreadPatchScope.WindowsThreadMethods` for the
first time in the process (`GetThreadContext` after the first peer is suspended; `VirtualProtect` and
`ResumeThread` after all peers are suspended; `GetLastError`, `GetExitCodeThread`, `SetThreadContext` on
rarer paths).

The runtime binds a P/Invoke lazily on its first call. On CoreCLR and .NET Framework this runs the
prestub, which creates an IL marshalling stub and allocates from the process heap
(`PInvoke::CreateCLRToNativeILStub` -> `operator new` -> `RtlAllocateHeap`); it may also JIT the stub and
resolve the export (loader lock). If one of the suspended threads holds the process heap lock (or another
lock needed by that work), the patching thread blocks forever and every other thread stays suspended:
the process hangs.

## Environment

- RedBird.Core / RedBird.Backends.NativeX64 1.6.0 (`1.6.0+3e30d592b2204526e0c344835710decd6900ba77`,
  `net48` build), Windows 11 x64.
- Reproduced on .NET 10 (CoreCLR) and on .NET Framework 4.8.1 with the `net48` assemblies (on .NET
  Framework the patching thread waits in `clr!CreateNDirectStubWorker` -> `RtlAllocateHeap`). Mono (Unity)
  also binds P/Invokes lazily and has no `GC.TryStartNoGCRegion`; not tested there.
- Checked v1.7.0 sources (`src/RedBird.Core/Memory/ThreadPatchScope.cs`): the imports gained
  `[SuppressGCTransition]` under `NET5_0_OR_GREATER`, but nothing binds them before the suspension, and
  the `net48` build is unchanged in that respect.

## Observed hang (dump)

Patching thread:

```
ntdll!RtlpEnterCriticalSectionContended
ntdll!RtlpAllocateHeap
ucrtbase!malloc_base
coreclr!operator new
coreclr!PInvoke::CreateCLRToNativeILStub
coreclr!PInvoke::GetStubForILStub
coreclr!GetStubForInteropMethod
coreclr!MethodDesc::DoPrestub
coreclr!ThePreStub
RedBird.Core.Memory.ThreadPatchScope.ApplyCritical      [PrestubMethodFrame: WindowsThreadMethods.VirtualProtect]
RedBird.Core.Memory.ThreadPatchScope.Apply
RedBird.Backends.NativeX64.NativeDetour`1.ApplyPatch
RedBird.Backends.NativeX64.NativeDetour`1.Enable
```

Suspended owner of the heap critical section (here the .NET finalizer freeing unmanaged memory):

```
ntdll!NtFreeVirtualMemory
ntdll!RtlpDeCommitFreeBlock
ntdll!RtlFreeHeap
KERNELBASE!LocalFree
System.Runtime.InteropServices.Marshal.FreeHGlobal
System.Reflection.Internal.CriticalDisposableObject.Finalize
System.GC.RunFinalizers
```

`!locks` shows the heap critical section owned by the suspended finalizer thread. In our test suite this
happened in 11 of 29 runs of a single-threaded fixture (the only other active thread was the finalizer).

## Minimal repro

A console app (`net10.0`, x64, references the RedBird 1.6.0 assemblies). Peer threads keep taking the
process heap lock; the main thread installs a detour on a private native function:

```csharp
for (int t = 0; t < 8; t++)
    new Thread(() => { var rng = new Random(); while (true) Marshal.FreeHGlobal(Marshal.AllocHGlobal(rng.Next(32 * 1024, 256 * 1024))); })
        { IsBackground = true }.Start();
Thread.Sleep(50);

// push rbp; mov rbp,rsp; xor eax,eax; 8x nop; pop rbp; ret
byte[] code = { 0x55, 0x48, 0x89, 0xE5, 0x31, 0xC0, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x5D, 0xC3 };
IntPtr mem = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x40);
Marshal.Copy(code, 0, mem, code.Length);
Fn callback = () => 42;
var request = new DetourRequest<Fn> { Name = "repro", TargetAddress = (ulong)(long)mem, Callback = callback };
var backend = new NativeDetourBackend(new NativeDetourOptions { AllowedSchemes = DetourScheme.Indirect, FollowJumps = false });
var hook = (NativeDetour<Fn>)backend.CreateDetour(in request);
hook.Enable();   // hangs in most runs
```

Results (one process per run, 15 s timeout):

| Variant | Runs | Hangs |
|---|---|---|
| as above, 8 heap threads, .NET 10 | 40 | 35 |
| as above, 8 heap threads, same code built for .NET Framework 4.8.1 | 15 | 3 |
| `Marshal.Prelink` of every `WindowsThreadMethods` method before `Enable()`, 4 heap threads, .NET 10 | 40 | 0 |
| same, 8 heap threads, .NET 10 | 40 | 0 |
| same, 8 heap threads, .NET Framework 4.8.1 | 40 | 0 |

Note: `Marshal.PrelinkAll(typeof(WindowsThreadMethods))` is not enough because it only visits public
methods; with it, 3 of 15 runs still hung in the `VirtualProtect` prestub.

## Suggested fix

Make sure no code that can block on a lock runs between the first `SuspendThread` and the last
`ResumeThread`:

1. Bind every P/Invoke used inside the critical window before the first peer is suspended, once per
   process (e.g. in the static constructor of `ThreadPatchScope` or at the start of `Apply`):
   `Marshal.Prelink` on each `WindowsThreadMethods` method (works on CoreCLR/.NET Framework), plus a
   harmless warm-up call of each one (e.g. `SuspendThread(IntPtr.Zero)`, `ResumeThread(IntPtr.Zero)`,
   `GetThreadContext`/`SetThreadContext` with an invalid handle and a valid zeroed context buffer,
   `VirtualProtect(IntPtr.Zero, 0, ...)`, `GetExitCodeThread`, `GetLastError`), because Mono compiles the
   managed-to-native wrapper on the first call and its `Marshal.Prelink` support may not create it.
2. More robust: perform the whole suspend / context fix-up / protect / write / restore / resume sequence
   in native code that only calls kernel32/ntdll directly (like the Linux companion), or call the
   functions through unmanaged function pointers resolved with `GetProcAddress` before suspending
   (`NativeMethods` already does this for `VirtualProtect`), so that no runtime stub generation, JIT,
   loader-lock or heap work can happen while peers are suspended.
3. Optionally document that the suspension window must not run any code that allocates or takes locks,
   and that the first `Enable()` in a process is the critical one.

Workaround for users until then: call `Marshal.Prelink` for each method of
`RedBird.Core.Memory.ThreadPatchScope+WindowsThreadMethods` (reflection, `BindingFlags.NonPublic`) once
before the first suspending `Enable()`, or set `SuspendThreadsDuringPatch = false` where no other thread
can execute the patched code.
