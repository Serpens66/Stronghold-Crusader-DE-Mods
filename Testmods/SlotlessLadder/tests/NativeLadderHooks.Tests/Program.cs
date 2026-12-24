using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using RedBird.X64.Hooks;
using static Iced.Intel.AssemblerRegisters;

internal static class Program
{
    private const int Page = 0x1000;
    private const int Arrival = 0x185691;
    private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InvokeArrival(IntPtr actor);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Probe();
    private static readonly Probe NoOp = () => { };

    private static void Main(string[] args)
    {
        byte[] image = File.ReadAllBytes(args[0]);
        Require(Convert.ToHexString(SHA256.HashData(image)) == NativeHash, "Wrong native image");
        VerifyEntry(image, 0x1950B0, 6);
        VerifyEntry(image, 0x19AB10, 10);
        VerifyArrival(image);
        Console.WriteLine("PASS installed RedBird entry spans and real arrival stub (stock portal, stock completion, private entry)");
    }

    private static void VerifyEntry(byte[] image, int rva, int displaced)
    {
        // Full backend scan window ends immediately before a no-access page.
        int length = NativeDetourBackend.Instance.Options.FunctionScanLimit + 16;
        int pages = (length + Page - 1) / Page;
        IntPtr arena = Allocate((pages + 1) * Page);
        Protect(arena + pages * Page, Page, 1);
        try
        {
            IntPtr body = arena + pages * Page - length;
            Write(body, BytesAt(image, rva, length));
            ulong target = (ulong)body.ToInt64();
            var request = new DetourRequest<Probe> { Name = $"offline ladder {rva:X}", TargetAddress = target, Callback = NoOp };
            using var hook = NativeDetourBackend.Instance.CreateDetour(in request) as NativeDetour<Probe>;
            Require(hook != null && hook.Scheme.ToString() == "Indirect" && hook.DisplacedByteCount == displaced &&
                    !hook.IsInstalled && hook.Original != null, $"Wrong detour contract at {rva:X}");
        }
        finally { Release(arena); }
    }

    private static void VerifyArrival(byte[] image)
    {
        IntPtr arena = Allocate(3 * Page);
        IntPtr actor = arena + Page;
        IntPtr state = actor + 0x900;
        Protect(arena + 2 * Page, Page, 1);
        try
        {
            IntPtr target = arena + 0x100;
            ulong module = (ulong)target.ToInt64() - Arrival;
            Write(target, BytesAt(image, Arrival, 14));
            // Fixture entry: push rdi/r12/rsi; mov rdi,rcx; xor r12d,r12d;
            // mov esi,77; use a relative jump to the copied arrival instruction.
            byte[] prologue = Convert.FromHexString("57415456488BF94533E4BE4D000000E9");
            Write(arena, prologue);
            Marshal.WriteInt32(arena + prologue.Length, 0x100 - (prologue.Length + 4));
            // Three observers are mutually exclusive. ESI distinguishes original zero handling.
            Write(target + 14, Convert.FromHexString("8BC683C00A5E415C5FC3"));
            Write(target + (0x1856AE - Arrival), Convert.FromHexString("8BC683C0145E415C5FC3"));
            Write(target + (0x1856B8 - Arrival), Convert.FromHexString("8BC683C01E5E415C5FC3"));
            Protect(arena, Page, 0x20);

            var mod = Assembly.Load("SlotlessLadder");
            var type = mod.GetType("SlotlessLadder.NativeLadderHooks", throwOnError: true);
            var prepare = type.GetMethod("PrepareArrival", BindingFlags.Static | BindingFlags.NonPublic);
            // A native body exercises the same position of ContextStub without instantiating the
            // Mono-specific callback transport in the CoreCLR subprocess.
            Func<X64InlineHook, InlineHookGenerator> factory = _ => (a, _, _) =>
            {
                a.mov(rax, (ulong)state.ToInt64());
                a.inc(__dword_ptr[rax + 4]);
                a.mov(eax, __dword_ptr[rax]);
            };
            using var hook = (X64InlineHook)prepare.Invoke(null, new object[] { module, factory });
            hook.Enable();
            var run = Marshal.GetDelegateForFunctionPointer<InvokeArrival>(arena);
            Marshal.WriteInt16(actor + 0x8EC, 4);
            Require(run(actor) == 97 && Marshal.ReadInt32(state + 4) == 0, "Stock portal branch changed or called managed");
            Marshal.WriteInt16(actor + 0x8EC, 0);
            Require(run(actor) == 10 && Marshal.ReadInt32(state + 4) == 1, "Stock completion failed to clear ESI");
            Marshal.WriteInt32(state, 1);
            Require(run(actor) == 107 && Marshal.ReadInt32(state + 4) == 2, "Private entrance did not resume stock success");
        }
        finally { Release(arena); }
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
        if (!VirtualProtect(ptr, (UIntPtr)size, protection, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (protection == 0x20 && !FlushInstructionCache(GetCurrentProcess(), ptr, (UIntPtr)size))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void Write(IntPtr ptr, byte[] bytes) => Marshal.Copy(bytes, 0, ptr, bytes.Length);
    private static void Release(IntPtr arena) => VirtualFree(arena, UIntPtr.Zero, 0x8000);
    private static void Require(bool good, string description)
    {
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
