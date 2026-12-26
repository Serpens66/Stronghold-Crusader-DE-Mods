using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Iced.Intel;
using RedBird.X64.Hooks;
using static Iced.Intel.AssemblerRegisters;

// Spearman ladder defence (Pathfinding/src/UnitCommands/Ladders/SlotlessLadderDefense.cs): the real
// generated stub runs on the copied native span 0x18E859..0x18E86B. Fixture code stands in for the call
// 0x18E86B (stock E2C60) and the accepted continuation 0x18E870; a native body stands in for the managed
// context callback at the same position (as the SlotlessLadder offline test does for the arrival hook).
internal static class Program
{
    private const int Page = 0x1000;
    private const int Span = 0x18E859, Call = 0x18E86B, Accepted = 0x18E870, PathManager = 0x60AD660;
    private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
    private static readonly byte[] AuditedSpan = Convert.FromHexString("440FBF8433EA0800008BD1488D0DF5EDF105");
    private static readonly byte[] AuditedContinuation = Convert.FromHexString("E8F043F5FF85C00F84A2000000");

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Run(IntPtr unitManager, int laddermanOffset, int component, int ladderman);

    private static int checks;

    private static void VerifyLadderPlaces()
    {
        const int offset = 0x1B344, stride = 12, end = offset + 500 * stride;
        var type = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "Pathfinding.dll"))
            .GetType("Pathfinding.UnitCommands.UnitCommandPathRuntime", true);
        var clear = type.GetMethod("ClearLadderPlaces", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate<Action<IntPtr, bool, bool, bool>>();
        IntPtr manager = Marshal.AllocHGlobal(end + 1);
        try
        {
            var bytes = new byte[end + 1];
            Array.Fill(bytes, (byte)0x55);
            Marshal.Copy(bytes, 0, manager, bytes.Length);
            clear(manager, true, true, true);
            clear(manager, false, false, true);
            clear(manager, false, true, false);
            Marshal.Copy(manager, bytes, 0, bytes.Length);
            Require(Array.TrueForAll(bytes, b => b == 0x55), "Cancelled or invalid order touched results");
            clear(manager, false, true, true);
            Marshal.Copy(manager, bytes, 0, bytes.Length);
            Require(bytes[offset - 1] == 0x55 && bytes[end] == 0x55, "Ladder reset crossed result bounds");
            Require(bytes.AsSpan(offset, end - offset).IndexOfAnyExcept((byte)0) < 0, "Empty search retained old results");
            for (int i = 0; i < 50; i++) Marshal.WriteInt32(manager, offset + i * stride, i + 1);
            Require(Marshal.ReadInt32(manager, offset + 50 * stride) == 0, "Full 50-place search lacks terminator");
        }
        finally { Marshal.FreeHGlobal(manager); }
    }

    private static void Main(string[] args)
    {
        string dll = args.Length > 0 ? args[0] :
            @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll";
        byte[] image = File.ReadAllBytes(dll);
        Require(Convert.ToHexString(SHA256.HashData(image)) == NativeHash, "Wrong native image");
        Require(BytesAt(image, Span, AuditedSpan.Length).AsSpan().SequenceEqual(AuditedSpan), "Defence span bytes changed");
        Require(BytesAt(image, Call, AuditedContinuation.Length).AsSpan().SequenceEqual(AuditedContinuation), "Defence continuation changed");
        VerifyLadderPlaces();
        VerifyStub(image);
        Console.WriteLine($"PASS ladder defence stub: {checks} checks (stock portal, slotless rejected, slotless accepted, registers)");
    }

    private static void VerifyStub(byte[] image)
    {
        IntPtr arena = Allocate(4 * Page);
        IntPtr units = arena + 2 * Page;   // unit manager stand-in: RSI
        IntPtr state = arena + 3 * Page;   // [0] answer, [4] body calls, [8] RCX at the stock call, [16] R8D, [20] EDX, [24] R14D, [28] ECX in body
        try
        {
            IntPtr target = arena + 0x800;
            ulong module = (ulong)target.ToInt64() - Span;
            Write(target, BytesAt(image, Span, AuditedSpan.Length));
            ulong s = (ulong)state.ToInt64();
            // Entry: save nonvolatiles, RSI = units, RBX = ladderman offset, ECX = component, R14 = ladderman.
            Emit(arena, a =>
            {
                a.push(rbx); a.push(rsi); a.push(r14);
                a.mov(rsi, rcx); a.movsxd(rbx, edx); a.mov(ecx, r8d); a.movsxd(r14, r9d);
                a.mov(rax, (ulong)target.ToInt64()); a.jmp(rax);
            });
            // 0x18E86B: five bytes up to 0x18E870, so jump to the stock E2C60 stand-in, which records its
            // arguments and returns 1000 + EDX.
            IntPtr stock = arena + 0x400;
            Emit(target + (Call - Span), a => a.jmp((ulong)stock.ToInt64()), Accepted - Call);
            Emit(stock, a =>
            {
                a.mov(rax, s); a.mov(__qword_ptr[rax + 8], rcx); a.mov(__dword_ptr[rax + 16], r8d);
                a.mov(__dword_ptr[rax + 20], edx); a.lea(eax, __dword_ptr[rdx + 1000]);
                a.pop(r14); a.pop(rsi); a.pop(rbx); a.ret();
            });
            // 0x18E870: accepted continuation returns 2000 + EAX.
            Emit(target + (Accepted - Span), a =>
            {
                a.add(eax, 2000); a.pop(r14); a.pop(rsi); a.pop(rbx); a.ret();
            });
            Protect(arena, 2 * Page, 0x40);

            var hooks = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "Pathfinding.dll")).GetType("Pathfinding.UnitCommands.NativeLadderHooks", throwOnError: true);
            var prepare = hooks.GetMethod("PrepareDefense", BindingFlags.Static | BindingFlags.NonPublic);
            Require(prepare != null, "PrepareDefense missing");
            Func<X64InlineHook, InlineHookGenerator> factory = _ => (a, _, _) =>
            {
                a.mov(rax, s);
                a.inc(__dword_ptr[rax + 4]);
                a.mov(__dword_ptr[rax + 24], r14d);
                a.mov(__dword_ptr[rax + 28], ecx);
                a.mov(eax, __dword_ptr[rax]);
            };
            using var hook = (X64InlineHook)prepare.Invoke(null, new object[] { module, factory });
            Require(hook.DisplacedByteCount == AuditedSpan.Length, "Displaced byte count differs");
            hook.Enable();
            var run = Marshal.GetDelegateForFunctionPointer<Run>(arena);
            const int ladderman = 37, component = 46;
            ulong pathManager = module + PathManager;

            // Native portal id: stock call with the original arguments, no managed answer.
            // RBX + RSI + 0x8EA addresses this word (the real RBX is ladderman * 0x490).
            IntPtr portal = units + 0x100;
            int localOffset = 0x100 - 0x8EA;
            Marshal.WriteInt16(portal, 12);
            Require(run(units, localOffset, component, ladderman) == 1000 + component, "Native portal left the stock call");
            Require(Marshal.ReadInt32(state + 4) == 0, "Native portal entered the managed answer");
            Require((ulong)Marshal.ReadInt64(state + 8) == pathManager, "Stock call lost the path manager");
            Require(Marshal.ReadInt32(state + 16) == 12 && Marshal.ReadInt32(state + 20) == component, "Stock call arguments changed");

            // Portal id 0, not a slotless ladder: managed answer 0, then the stock call with portal 0.
            Marshal.WriteInt16(portal, 0);
            Marshal.WriteInt32(state, 0);
            Require(run(units, localOffset, component, ladderman) == 1000 + component, "Rejected slotless answer left the stock call");
            Require(Marshal.ReadInt32(state + 4) == 1, "Portal 0 did not ask the managed answer");
            Require(Marshal.ReadInt32(state + 24) == ladderman && Marshal.ReadInt32(state + 28) == component, "Answer saw wrong registers");
            Require((ulong)Marshal.ReadInt64(state + 8) == pathManager && Marshal.ReadInt32(state + 16) == 0 &&
                    Marshal.ReadInt32(state + 20) == component, "Stock call after the answer lost its arguments");

            // Portal id 0, slotless ladder accepted: skip the call, continue at 0x18E870 with EAX = 1.
            Marshal.WriteInt32(state, 1);
            Marshal.WriteInt64(state + 8, 0);
            Require(run(units, localOffset, component, ladderman) == 2001, "Accepted slotless answer did not continue with 1");
            Require(Marshal.ReadInt32(state + 4) == 2 && Marshal.ReadInt64(state + 8) == 0, "Accepted answer still called stock");
        }
        finally { Release(arena); }
    }

    private static void Emit(IntPtr at, Action<Assembler> body, int limit = 0x400)
    {
        var a = new Assembler(64);
        body(a);
        using var stream = new MemoryStream();
        a.Assemble(new StreamCodeWriter(stream), (ulong)at.ToInt64());
        byte[] code = stream.ToArray();
        Require(code.Length <= limit, "Fixture block overflows its slot");
        Write(at, code);
    }

    private static byte[] BytesAt(byte[] pe, int rva, int length)
    {
        int header = BitConverter.ToInt32(pe, 0x3C);
        int sections = BitConverter.ToUInt16(pe, header + 6);
        int table = header + 24 + BitConverter.ToUInt16(pe, header + 20);
        for (int section = 0; section < sections; section++)
        {
            int entry = table + section * 40;
            int address = BitConverter.ToInt32(pe, entry + 12);
            int rawSize = BitConverter.ToInt32(pe, entry + 16);
            if (rva >= address && rva + length <= address + rawSize)
                return pe.AsSpan(BitConverter.ToInt32(pe, entry + 20) + rva - address, length).ToArray();
        }
        throw new InvalidDataException($"RVA {rva:X} has no file bytes");
    }

    private static IntPtr Allocate(int size)
    {
        IntPtr ptr = VirtualAlloc(IntPtr.Zero, (UIntPtr)size, 0x3000, 0x04);
        if (ptr == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        return ptr;
    }

    private static void Protect(IntPtr ptr, int size, uint protection)
    {
        if (!VirtualProtect(ptr, (UIntPtr)size, protection, out _) ||
            !FlushInstructionCache(GetCurrentProcess(), ptr, (UIntPtr)size))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void Write(IntPtr ptr, byte[] bytes) => Marshal.Copy(bytes, 0, ptr, bytes.Length);
    private static void Release(IntPtr arena) => VirtualFree(arena, UIntPtr.Zero, 0x8000);
    private static void Require(bool good, string description)
    {
        checks++;
        if (!good) throw new InvalidOperationException(description);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint type);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
