// TEMP_SIM_FREEZE_PROBE (12.12.2026, route-chains ladder->ladder freeze, runs 027/028): development-only
// (SERP_DEVDIAG). When the simulation tick stops for 8 s while the process lives, a watchdog thread samples the
// simulation thread's instruction pointer and a copy of its stack, then resolves the addresses (module + offset,
// otherwise Mono's mono_pmip for JIT code). Remove this file and its call in EnemyGatePathfindingRuntime.DevDiag.cs
// after the diagnosis.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using SHCDESE.API;

namespace Pathfinding.Diagnostics
{
    internal static unsafe class SimFreezeProbe
    {
        private static int started;
        private static long lastTickStamp;
        private static int simThreadId, lastTick;
        private static Thread watchdog;
        private static Action<int> tickHandler;

        internal static void Start()
        {
            if (Interlocked.Exchange(ref started, 1) != 0) return;
            // Rooted statically for the process lifetime (DevDiag only).
            tickHandler = OnTick;
            GameTimeManagerAPI.Instance.OnTick += tickHandler;
            watchdog = new Thread(Watch) { IsBackground = true, Name = "SimFreezeProbe" };
            watchdog.Start();
            Shared.DevDiag.Log(() => "SIM_FREEZE_PROBE armed");
        }

        private static void OnTick(int tick)
        {
            Volatile.Write(ref simThreadId, (int)GetCurrentThreadId());
            Volatile.Write(ref lastTick, tick);
            Volatile.Write(ref lastTickStamp, Stopwatch.GetTimestamp());
        }

        private static void Watch()
        {
            long dumpedFor = 0;
            int dumps = 0, beat = 0;
            while (true)
            {
                Thread.Sleep(500);
                try
                {
                    // Memory trend (run 028: 5.5 GB working set at the freeze): every 30 s, only while ticks advance,
                    // so a frozen game leaves the log silent and the test wrapper's stall detection still fires.
                    if (++beat % 60 == 0 && (Stopwatch.GetTimestamp() - Volatile.Read(ref lastTickStamp)) < Stopwatch.Frequency * 8)
                    {
                        long managed = GC.GetTotalMemory(false), working = Environment.WorkingSet;
                        int collections = GC.CollectionCount(0), tick = Volatile.Read(ref lastTick);
                        Shared.DevDiag.Log(() => $"SIM_FREEZE_PROBE memory managedMB={managed >> 20} workingMB={working >> 20} gc0={collections} tick={tick}");
                    }
                    long stamp = Volatile.Read(ref lastTickStamp);
                    if (stamp == 0) continue;
                    double idle = (Stopwatch.GetTimestamp() - stamp) / (double)Stopwatch.Frequency;
                    if (idle < 8) { dumps = 0; continue; }
                    // Paused or menu: ticks also stop. Two dumps per stall (8 s, 20 s) are enough to compare.
                    if (dumpedFor == stamp && (dumps >= 2 || idle < 20)) continue;
                    dumpedFor = stamp;
                    dumps++;
                    Dump(idle);
                }
                catch (Exception ex) { Shared.DevDiag.Log(() => "SIM_FREEZE_PROBE failed: " + ex); }
            }
        }

        private const int StackQwords = 2048;

        private static void Dump(double idle)
        {
            int thread = Volatile.Read(ref simThreadId), tick = Volatile.Read(ref lastTick);
            IntPtr handle = OpenThread(0x0002 | 0x0008 | 0x0040, false, (uint)thread); // SUSPEND_RESUME | GET_CONTEXT | QUERY_INFORMATION
            if (handle == IntPtr.Zero) { Shared.DevDiag.Log(() => $"SIM_FREEZE_PROBE OpenThread({thread}) failed {Marshal.GetLastWin32Error()}"); return; }
            var rips = new List<ulong>();
            var stack = new ulong[StackQwords];
            int stackCount = 0;
            ulong firstRsp = 0;
            byte* raw = stackalloc byte[1232 + 16];
            byte* context = (byte*)(((ulong)raw + 15) & ~15UL);
            try
            {
                for (int sample = 0; sample < 12; sample++)
                {
                    if (SuspendThread(handle) == uint.MaxValue) break;
                    try
                    {
                        for (int i = 0; i < 1232; i++) context[i] = 0;
                        *(uint*)(context + 0x30) = 0x00100003; // CONTEXT_AMD64 | CONTROL | INTEGER
                        if (!GetThreadContext(handle, context)) continue;
                        rips.Add(*(ulong*)(context + 0xF8));
                        if (sample == 0)
                        {
                            firstRsp = *(ulong*)(context + 0x98);
                            // Copy only inside the committed stack region (no reads past its end).
                            MEMORY_BASIC_INFORMATION info;
                            if (VirtualQuery((IntPtr)(long)firstRsp, out info, (IntPtr)sizeof(MEMORY_BASIC_INFORMATION)) != IntPtr.Zero)
                            {
                                ulong end = (ulong)(long)info.BaseAddress + (ulong)(long)info.RegionSize;
                                stackCount = (int)Math.Min(StackQwords, (end - firstRsp) / 8);
                                for (int i = 0; i < stackCount; i++) stack[i] = ((ulong*)firstRsp)[i];
                            }
                        }
                    }
                    finally { ResumeThread(handle); }
                    Thread.Sleep(50);
                }
            }
            finally { CloseHandle(handle); }
            // Resolution after resuming: mono_pmip and the module lookups may take locks the suspended thread holds.
            var text = new StringBuilder();
            text.Append($"SIM_FREEZE_PROBE idle={idle:F1}s tick={tick} thread={thread} rsp=0x{firstRsp:X} rips=");
            foreach (ulong rip in rips) text.Append(' ').Append(Describe(rip));
            Shared.DevDiag.Log(() => text.ToString());
            var frames = new StringBuilder("SIM_FREEZE_PROBE stack (code addresses from RSP upward):");
            int shown = 0;
            for (int i = 0; i < stackCount && shown < 60; i++)
            {
                string d = DescribeCode(stack[i]);
                if (d == null) continue;
                frames.Append(" | +").Append((i * 8).ToString("X")).Append(' ').Append(d);
                shown++;
            }
            Shared.DevDiag.Log(() => frames.ToString());
            DumpOtherThreads(thread);
        }

        // Every other thread of the process: instruction pointer and the first resolvable code addresses of its
        // stack (who holds the GC or a lock the simulation thread waits for). Raw copies first, resolution after
        // all threads were resumed.
        private static void DumpOtherThreads(int simThread)
        {
            int self = (int)GetCurrentThreadId();
            uint pid = (uint)Process.GetCurrentProcess().Id;
            var ids = new List<uint>();
            IntPtr snapshot = CreateToolhelp32Snapshot(0x4, 0);
            if (snapshot == (IntPtr)(-1)) return;
            try
            {
                var entry = new THREADENTRY32 { dwSize = (uint)sizeof(THREADENTRY32) };
                for (bool ok = Thread32First(snapshot, ref entry); ok; ok = Thread32Next(snapshot, ref entry))
                    if (entry.th32OwnerProcessID == pid && entry.th32ThreadID != (uint)self && entry.th32ThreadID != (uint)simThread)
                        ids.Add(entry.th32ThreadID);
            }
            finally { CloseHandle(snapshot); }
            const int Qwords = 1024;
            var captures = new List<(uint Id, ulong Rip, ulong[] Stack, int Count)>();
            byte* raw = stackalloc byte[1232 + 16];
            byte* context = (byte*)(((ulong)raw + 15) & ~15UL);
            foreach (uint id in ids)
            {
                IntPtr handle = OpenThread(0x0002 | 0x0008 | 0x0040, false, id);
                if (handle == IntPtr.Zero) continue;
                try
                {
                    if (SuspendThread(handle) == uint.MaxValue) continue;
                    var stack = new ulong[Qwords];
                    int count = 0;
                    ulong rip = 0;
                    try
                    {
                        for (int i = 0; i < 1232; i++) context[i] = 0;
                        *(uint*)(context + 0x30) = 0x00100003;
                        if (GetThreadContext(handle, context))
                        {
                            rip = *(ulong*)(context + 0xF8);
                            ulong rsp = *(ulong*)(context + 0x98);
                            MEMORY_BASIC_INFORMATION info;
                            if (VirtualQuery((IntPtr)(long)rsp, out info, (IntPtr)sizeof(MEMORY_BASIC_INFORMATION)) != IntPtr.Zero)
                            {
                                ulong end = (ulong)(long)info.BaseAddress + (ulong)(long)info.RegionSize;
                                count = (int)Math.Min(Qwords, (end - rsp) / 8);
                                for (int i = 0; i < count; i++) stack[i] = ((ulong*)rsp)[i];
                            }
                        }
                    }
                    finally { ResumeThread(handle); }
                    captures.Add((id, rip, stack, count));
                }
                finally { CloseHandle(handle); }
            }
            foreach (var capture in captures)
            {
                var line = new StringBuilder($"SIM_FREEZE_PROBE thread={capture.Id} rip={Describe(capture.Rip)}:");
                int shown = 0;
                bool managed = false;
                for (int i = 0; i < capture.Count && shown < 14; i++)
                {
                    string d = DescribeCode(capture.Stack[i]);
                    if (d == null) continue;
                    if (d.StartsWith("jit:", StringComparison.Ordinal) || d.StartsWith("CrusaderDE", StringComparison.Ordinal)) managed = true;
                    line.Append(" | ").Append(d.Length > 160 ? d.Substring(0, 160) : d);
                    shown++;
                }
                // Run 035: the GC lock holder had no managed frame and was filtered out; log every thread.
                Shared.DevDiag.Log(() => (managed ? "" : "native ") + line.ToString());
            }
            Shared.DevDiag.Log(() => $"SIM_FREEZE_PROBE threads={captures.Count}");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct THREADENTRY32
        {
            public uint dwSize, cntUsage, th32ThreadID, th32OwnerProcessID;
            public int tpBasePri, tpDeltaPri;
            public uint dwFlags;
        }

        [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);
        [DllImport("kernel32.dll")] private static extern bool Thread32First(IntPtr snapshot, ref THREADENTRY32 entry);
        [DllImport("kernel32.dll")] private static extern bool Thread32Next(IntPtr snapshot, ref THREADENTRY32 entry);

        private static string Describe(ulong address) => DescribeCode(address) ?? $"0x{address:X}";

        // Module + offset for loaded images; Mono method name for JIT code; null for anything else.
        private static string DescribeCode(ulong address)
        {
            if (address < 0x10000) return null;
            if (GetModuleHandleExW(0x4 | 0x2, (IntPtr)(long)address, out IntPtr module) && module != IntPtr.Zero) // FROM_ADDRESS | UNCHANGED_REFCOUNT
            {
                var name = new StringBuilder(260);
                GetModuleFileNameW(module, name, 260);
                string file = System.IO.Path.GetFileName(name.ToString());
                ulong offset = address - (ulong)(long)module;
                // Only executable section addresses are plausible return addresses; data pointers are skipped.
                MEMORY_BASIC_INFORMATION info;
                if (VirtualQuery((IntPtr)(long)address, out info, (IntPtr)sizeof(MEMORY_BASIC_INFORMATION)) == IntPtr.Zero ||
                    (info.Protect & 0xF0) == 0) return null;
                return $"{file}+0x{offset:X}";
            }
            try
            {
                IntPtr method = mono_pmip((IntPtr)(long)address);
                return method == IntPtr.Zero ? null : "jit:" + Marshal.PtrToStringAnsi(method);
            }
            catch { return null; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State, Protect, Type;
        }

        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32.dll")] private static extern uint SuspendThread(IntPtr thread);
        [DllImport("kernel32.dll")] private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll")] private static extern bool GetThreadContext(IntPtr thread, byte* context);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern IntPtr VirtualQuery(IntPtr address, out MEMORY_BASIC_INFORMATION info, IntPtr length);
        [DllImport("kernel32.dll")] private static extern bool GetModuleHandleExW(uint flags, IntPtr address, out IntPtr module);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileNameW(IntPtr module, StringBuilder name, int size);
        [DllImport("mono-2.0-bdwgc.dll")] private static extern IntPtr mono_pmip(IntPtr ip);
    }
}
