// Minimal repro: RedBird NativeDetour.Enable() with SuspendThreadsDuringPatch=true deadlocks when a
// suspended peer thread holds the process heap lock while the first call of a lazily bound P/Invoke
// (VirtualProtect/ResumeThread/GetThreadContext inside ThreadPatchScope.ApplyCritical) creates its
// marshalling stub. Usage: RbRepro <none|prelink> [hammerThreads]
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;

internal static unsafe class Program
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long Fn();
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr s, uint t, uint p);
    private static volatile bool stop;

    private static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "none";
        int hammers = args.Length > 1 ? int.Parse(args[1]) : 4;
        // Peer threads that keep taking the process heap lock (blocks above the LFH size limit).
        for (int t = 0; t < hammers; t++)
        {
            var th = new Thread(() =>
            {
                var rng = new Random(Environment.CurrentManagedThreadId);
                while (!stop) { IntPtr p = Marshal.AllocHGlobal(rng.Next(32 * 1024, 256 * 1024)); Marshal.FreeHGlobal(p); }
            }) { IsBackground = true };
            th.Start();
        }
        Thread.Sleep(50);
        if (mode == "prelink")
        {
            // Workaround: bind the stubs before any peer is suspended (CoreCLR/.NET Framework).
            Type t = typeof(NativeDetourBackend).Assembly.GetType("RedBird.Core.Memory.ThreadPatchScope+WindowsThreadMethods")
                ?? Type.GetType("RedBird.Core.Memory.ThreadPatchScope+WindowsThreadMethods, RedBird.Core", true);
            // PrelinkAll only visits public methods; these DllImports are internal.
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                Marshal.Prelink(m);
        }
        // A private native function: push rbp; mov rbp,rsp; xor eax,eax; 8x nop; pop rbp; ret
        byte[] code = { 0x55, 0x48, 0x89, 0xE5, 0x31, 0xC0, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x5D, 0xC3 };
        IntPtr mem = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x40);
        Marshal.Copy(code, 0, mem, code.Length);
        Fn callback = () => 42;
        var request = new DetourRequest<Fn> { Name = "repro", TargetAddress = (ulong)(long)mem, Callback = callback };
        var backend = new NativeDetourBackend(new NativeDetourOptions { AllowedSchemes = DetourScheme.Indirect, FollowJumps = false });
        var hook = (NativeDetour<Fn>)backend.CreateDetour(in request);
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} enabling (mode={mode})");
        hook.Enable();
        stop = true;
        long r = Marshal.GetDelegateForFunctionPointer<Fn>(mem)();
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} enabled, hooked call returned {r}");
        GC.KeepAlive(callback); GC.KeepAlive(hook);
        return r == 42 ? 0 : 1;
    }
}
