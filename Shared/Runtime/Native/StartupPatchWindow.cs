using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using BepInEx.Logging;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using RedBird.Core.Memory;

namespace Shared
{
    /// <summary>
    /// Thread-bound startup patch window of one mod: its CrusaderLibrary.LibraryLoaded handler.
    /// RedBird's NativeX64 backend suspends every other process thread around each detour patch by default
    /// (ThreadPatchScope). Its first suspending Enable() of a process can deadlock (the P/Invokes are bound
    /// only after the peers are suspended; Findings/RedBird-ThreadPatchScope-Deadlock.md). At LibraryLoaded
    /// the native library has just loaded and no simulation, AI, pathing or rendering code of the game has
    /// run, so no other thread can execute a hooked entry: detours there are written without suspension,
    /// like the Script Extender's own (DetourManager) and APIShared's NativeStartupPatchWindow.
    /// Installations outside the window (another thread, later) keep the given backend with suspension.
    /// </summary>
    internal static class StartupPatchWindow
    {
        // Managed ID of the thread that opened the window (0 = closed).
        private static int windowThread;

        internal static bool IsOpen
        {
            get
            {
                int thread = Volatile.Read(ref windowThread);
                return thread != 0 && thread == Thread.CurrentThread.ManagedThreadId;
            }
        }

        /// <summary>
        /// Opens the window on the current thread for the synchronous LibraryLoaded handler and binds RedBird's
        /// thread-patch imports for later suspending installations. Dispose at the end of the handler.
        /// </summary>
        internal static Scope Open(ManualLogSource log)
        {
            RedBirdThreadPatchPrelink.EnsureBound(log);
            return new Scope(Interlocked.Exchange(ref windowThread, Thread.CurrentThread.ManagedThreadId));
        }

        internal readonly struct Scope : IDisposable
        {
            private readonly int previous;
            internal Scope(int previousThread) { previous = previousThread; }
            public void Dispose() => Volatile.Write(ref windowThread, previous);
        }

        /// <summary>
        /// Inside the window: the same NativeX64 options without thread suspension (null = the transaction
        /// default backend). Outside: the given backend unchanged. Other backends are never changed.
        /// </summary>
        internal static IHookBackend Backend(IHookBackend backend = null)
        {
            if (!IsOpen)
                return backend;
            NativeDetourOptions options = backend == null
                ? NativeDetourBackend.Instance.Options
                : (backend as NativeDetourBackend)?.Options;
            if (options == null || !options.SuspendThreadsDuringPatch)
                return backend;
            return new NativeDetourBackend(options with { SuspendThreadsDuringPatch = false });
        }

        /// <summary>Typed form of <see cref="Backend"/> for direct NativeDetourBackend users.</summary>
        internal static NativeDetourBackend DetourBackend(NativeDetourBackend backend) =>
            (NativeDetourBackend)Backend(backend ?? throw new ArgumentNullException(nameof(backend)));
    }

    /// <summary>
    /// Safety net for installations that still suspend threads (outside a startup window): binds the
    /// P/Invokes of RedBird.Core.Memory.ThreadPatchScope+WindowsThreadMethods once per process before the
    /// first suspending Enable(), so ThreadPatchScope.ApplyCritical no longer creates marshalling stubs
    /// while every other thread is suspended. Additive; the published patches are unchanged.
    /// - Marshal.Prelink per method: PrelinkAll visits only public methods and these imports are internal.
    ///   Proven against the deadlock on CoreCLR and .NET Framework (Findings, repro table).
    /// - One harmless call of each import used inside the suspension window (invalid handle, null address,
    ///   zeroed context with ContextFlags 0): Mono compiles the managed-to-native wrapper on the first call,
    ///   and its Marshal.Prelink only resolves the export. NOT YET PROVEN IN THE GAME (Unity 2021.3 Mono):
    ///   whether this removes every lazy step of the first ApplyCritical there still needs an in-game check.
    /// The result is shared process-wide through an AppDomain slot (APIShared keeps its own copy with the
    /// same key), so the work and its log line happen once. Never throws.
    /// </summary>
    internal static class RedBirdThreadPatchPrelink
    {
        private const string ImportType = "RedBird.Core.Memory.ThreadPatchScope+WindowsThreadMethods";
        // Process-wide marker shared by every source copy (mods and APIShared): boxed bool = bound.
        internal const string ProcessSlot = "Serp.RedBirdThreadPatchPrelink.v1";
        private const int X64ContextBytes = 1232; // CONTEXT size RedBird passes; 16-byte aligned below.
        private const uint PageReadOnly = 0x02;
        private static readonly object Gate = new object();

        /// <summary>True when every import was prelinked and warmed; false (with a Warning) otherwise.</summary>
        internal static bool EnsureBound(ManualLogSource log)
        {
            lock (Gate)
            {
                try
                {
                    if (AppDomain.CurrentDomain.GetData(ProcessSlot) is bool done)
                        return done;
                }
                catch { }
                bool bound = Bind(out string problem, out int methods);
                try { AppDomain.CurrentDomain.SetData(ProcessSlot, bound); } catch { }
                if (bound)
                    DebugLogHelper.LogInfo(log, "RedBird thread-patch imports bound before the first suspending patch: " +
                        methods + " P/Invokes prelinked, 7 warmed (Mono effect unverified in game).");
                else
                {
                    string warning = "RedBird thread-patch imports could not be bound in advance; a suspending detour " +
                        "may still hang the first time (Findings/RedBird-ThreadPatchScope-Deadlock.md): " + problem;
                    // Without a caller log the warning still reaches the BepInEx log through the unowned source.
                    if (log != null) DebugLogHelper.LogWarning(log, warning);
                    else RuntimeHealth.Report("RedBirdThreadPatchPrelink", false, warning);
                }
                return bound;
            }
        }

        private static unsafe bool Bind(out string problem, out int methods)
        {
            methods = 0;
            var failures = new List<string>();
            Type imports;
            try { imports = typeof(CodePatch).Assembly.GetType(ImportType, false); }
            catch (Exception error) { problem = ImportType + " lookup failed: " + error.Message; return false; }
            if (imports == null)
            {
                problem = ImportType + " is missing in the installed RedBird.Core (internals changed; recheck the finding).";
                return false;
            }
            foreach (MethodInfo method in imports.GetMethods(BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                try { Marshal.Prelink(method); methods++; }
                catch (Exception error) { failures.Add(method.Name + " prelink: " + error.GetType().Name + " " + error.Message); }
            }

            // Calls ThreadPatchScope.ApplyCritical makes while peers are suspended. Each one fails without
            // effect: null thread handle (never valid; the current-thread pseudo handle is -2), null address
            // with size 0, and a zeroed context whose ContextFlags 0 selects no register set.
            IntPtr buffer = Marshal.AllocHGlobal(X64ContextBytes + 16 + 16);
            try
            {
                byte* raw = (byte*)buffer;
                for (int index = 0; index < X64ContextBytes + 32; index++) raw[index] = 0;
                void* context = (void*)(((long)raw + 15) & ~15L);
                uint* word = (uint*)((byte*)context + X64ContextBytes);
                Warm(imports, "SuspendThread", failures, IntPtr.Zero);
                Warm(imports, "ResumeThread", failures, IntPtr.Zero);
                // Pointer arguments are passed as null: Mono's reflection rejects System.Reflection.Pointer
                // boxes (in-game 12.12.2026). Every call fails on its null handle/address before any write.
                Warm(imports, "GetExitCodeThread", failures, IntPtr.Zero, null);
                Warm(imports, "GetThreadContext", failures, IntPtr.Zero, null);
                Warm(imports, "SetThreadContext", failures, IntPtr.Zero, null);
                Warm(imports, "VirtualProtect", failures, IntPtr.Zero, UIntPtr.Zero, PageReadOnly, null);
                Warm(imports, "GetLastError", failures);
            }
            finally { Marshal.FreeHGlobal(buffer); }
            problem = string.Join("; ", failures.ToArray());
            return failures.Count == 0;
        }

        private static void Warm(Type imports, string name, List<string> failures, params object[] arguments)
        {
            try
            {
                MethodInfo method = imports.GetMethod(name, BindingFlags.Static | BindingFlags.Public |
                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (method == null || method.GetParameters().Length != arguments.Length)
                {
                    failures.Add(name + " is missing or has another signature");
                    return;
                }
                method.Invoke(null, arguments);
            }
            catch (TargetInvocationException error)
            {
                failures.Add(name + " warm-up: " + error.InnerException?.GetType().Name + " " + error.InnerException?.Message);
            }
            catch (Exception error) { failures.Add(name + " warm-up: " + error.GetType().Name + " " + error.Message); }
        }
    }
}
