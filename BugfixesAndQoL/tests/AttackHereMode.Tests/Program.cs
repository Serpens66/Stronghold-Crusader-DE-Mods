using BugfixesAndQoL;
using Iced.Intel;
using RedBird.X64.Hooks;
using System;
using System.IO;
using System.Runtime.InteropServices;
using static Iced.Intel.AssemblerRegisters;

internal static unsafe class Program
{
    private const int Gate = 0x1000, Calls = 0x1004, Target = 0x1008, ModeAtCall = 0x100C,
        StackBefore = 0x1010, StackAfter = 0x1018, ReturnRegister = 0x1020,
        BuildingField = 0x1100, Entry = 0x2000;
    private const int BuildingSpecial = 0x8F9DE, ArmExit = 0x9075B;
    private const int Tribe = 0x7CC6720, WindowsShadowFrame = 0x40;
    private const int StopStager = 0x199B50, WallVoice = 0x11C490;
    private const ulong FlagsMask = 0x8D5;
    private static byte* image;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate ulong InvokeSite();

    private static int Main(string[] args)
    {
        var dll = File.ReadAllBytes(args[0]);
        image = (byte*)VirtualAlloc(IntPtr.Zero, (UIntPtr)0x7CD0000, 0x3000, 0x40);
        if (image == null) throw new InvalidOperationException("Could not allocate private fixture image.");
        try
        {
            WriteLeaf(StopStager, true);
            WriteLeaf(WallVoice, false);
            var count = 0;
            foreach (var site in AttackHereModeCode.Sites)
            {
                int continuation = site.Rva + site.Bytes.Length;
                int offset = FileOffset(dll, site.Rva);
                Require(dll.AsSpan(offset, site.Bytes.Length).SequenceEqual(site.Bytes), "Original bytes differ.");
                Marshal.Copy(dll, offset, (IntPtr)(image + site.Rva), 256);
                WriteExit(continuation, 1);
                if (site.Rva == AttackHereModeCode.Building) WriteExit(BuildingSpecial, 2);
                if (site.Rva == AttackHereModeCode.Arm) WriteExit(ArmExit, 2);

                using (var hook = new X64InlineHook(Address(site.Rva), site.Bytes.Length))
                {
                    Require(hook.DisplacedByteCount == site.Bytes.Length, "RedBird span differs.");
                    hook.Generate((a, original, resume) => AttackHereModeCode.Emit(a, original,
                        resume, Address(0), Address(Gate), site.Rva, site.Bytes.Length, site.InstructionCount));
                    foreach (int mode in new[] { 1, 5, 0x14, 0x16 })
                    foreach (int building in site.Rva == AttackHereModeCode.Building ? new[] { 0, 1, 2 } : new[] { 0 })
                    {
                        WriteEntry(site.Rva, building);
                        var invoke = Marshal.GetDelegateForFunctionPointer<InvokeSite>((IntPtr)(image + Entry));
                        int originalCursor = 0x20;
                        Snapshot vanilla = Run(invoke, mode, originalCursor, false);
                        hook.Enable();
                        Snapshot disabled = Run(invoke, mode, originalCursor, false);
                        Snapshot enabled = Run(invoke, mode, originalCursor, true);
                        hook.Disable();

                        string label = $"0x{site.Rva:X}, mode {mode}, building {building}";
                        Require(disabled.Equals(vanilla), label + ": disabled differs from Vanilla");
                        int calls = site.Rva == AttackHereModeCode.Stop || site.Rva == AttackHereModeCode.Wall ? 1 : 0;
                        Require(enabled.CallCount == calls && enabled.TargetArgument == vanilla.TargetArgument,
                            label + ": original call or argument changed");
                        Require(enabled.Accumulator == vanilla.Accumulator, label + ": accumulator changed");
                        if (site.Rva == AttackHereModeCode.Stop)
                            Require(enabled.ModeAtCall == mode, label + ": Stop must run before reset");

                        if (mode == AttackHereModeCode.AttackMode)
                        {
                            Require(enabled.Mode == 1 && enabled.Saved == 1 && enabled.Cursor == 0 && enabled.Resource == 0x6B,
                                label + ": local cursor reset differs");
                            Require(enabled.Exit == (site.Rva == AttackHereModeCode.Arm ? 2 : vanilla.Exit) &&
                                enabled.Flags == vanilla.Flags, label + ": continuation or flags changed");
                        }
                        else
                            Require(enabled.Equals(vanilla), label + ": other mode changed");
                        count++;
                    }
                }
            }
            Console.WriteLine($"PASS: {count} Attack Here native cases using the installed RedBird backend.");
            return 0;
        }
        finally { VirtualFree((IntPtr)image, UIntPtr.Zero, 0x8000); }
    }

    private static Snapshot Run(InvokeSite invoke, int mode, int cursor, bool enabled)
    {
        Value(Gate) = enabled ? 1 : 0;
        Value(Calls) = Value(Target) = Value(ModeAtCall) = 0;
        Value(AttackHereModeCode.CurrentMode) = Value(AttackHereModeCode.SavedMode) = mode;
        Value(AttackHereModeCode.CursorImage) = cursor;
        Value(AttackHereModeCode.CursorResource) = 0x56;
        ulong result = invoke();
        Require(*(ulong*)(image + StackBefore) == *(ulong*)(image + StackAfter), "Unexpected stack change in the native block.");
        return new Snapshot
        {
            Mode = Value(AttackHereModeCode.CurrentMode), Saved = Value(AttackHereModeCode.SavedMode),
            Cursor = Value(AttackHereModeCode.CursorImage), Resource = Value(AttackHereModeCode.CursorResource),
            CallCount = Value(Calls), TargetArgument = Value(Target), ModeAtCall = Value(ModeAtCall),
            Exit = (int)(result >> 32), Flags = result & FlagsMask, Accumulator = *(ulong*)(image + ReturnRegister)
        };
    }

    private static void WriteEntry(int site, int building) => Write(Entry, a =>
    {
        Value(BuildingField) = building == 2 ? 0x44 : 0;
        Value(Tribe) = 17;
        a.push(rbx); a.push(rdi); a.push(r12); a.sub(rsp, WindowsShadowFrame);
        a.mov(__qword_ptr[rsp + 0x30], rbx); a.mov(__qword_ptr[rsp + 0x38], rsi);
        a.mov(ebx, building); a.xor(r12d, r12d); a.mov(rdi, Address(BuildingField) - 0x12E);
        a.mov(r11, Address(StackBefore)); a.mov(__qword_ptr[r11], rsp);
        a.mov(eax, 0x54A3);
        a.mov(edx, 91); a.cmp(edx, 92);
        a.jmp(Address(site));
    });

    private static void WriteExit(int rva, int exit)
    {
        int landing = Entry + exit * 0x100;
        Write(rva, a => a.jmp(Address(landing)));
        Write(landing, a =>
        {
            a.mov(r11, Address(StackAfter)); a.mov(__qword_ptr[r11], rsp);
            a.mov(__qword_ptr[r11 + (ReturnRegister - StackAfter)], rax);
            a.pushfq(); a.pop(rax); a.mov(r11, (ulong)exit << 32); a.or(rax, r11);
            a.add(rsp, WindowsShadowFrame); a.pop(r12); a.pop(rdi); a.pop(rbx); a.ret();
        });
    }

    private static void WriteLeaf(int rva, bool isStop) => Write(rva, a =>
    {
        a.mov(r11, Address(Calls)); a.inc(__dword_ptr[r11]);
        a.mov(__dword_ptr[r11 + (Target - Calls)], edx);
        if (isStop)
        {
            a.mov(r10, Address(AttackHereModeCode.CurrentMode)); a.mov(eax, __dword_ptr[r10]);
            a.mov(__dword_ptr[r11 + (ModeAtCall - Calls)], eax);
        }
        a.ret();
    });

    private static void Write(int rva, Action<Assembler> generate)
    {
        var assembler = new Assembler(64);
        generate(assembler);
        var bytes = new ByteWriter();
        assembler.Assemble(bytes, Address(rva));
        Marshal.Copy(bytes.ToArray(), 0, (IntPtr)(image + rva), bytes.Length);
    }

    private static int FileOffset(byte[] dll, int rva)
    {
        int pe = BitConverter.ToInt32(dll, 0x3C);
        int section = pe + 24 + BitConverter.ToUInt16(dll, pe + 20);
        for (int index = 0; index < BitConverter.ToUInt16(dll, pe + 6); index++, section += 40)
        {
            int start = BitConverter.ToInt32(dll, section + 12);
            int size = BitConverter.ToInt32(dll, section + 16);
            if (rva >= start && rva - start < size)
                return BitConverter.ToInt32(dll, section + 20) + rva - start;
        }
        throw new InvalidDataException($"RVA 0x{rva:X} is outside the file sections.");
    }

    private static ulong Address(int rva) => (ulong)(image + rva);
    private static ref int Value(int rva) => ref *(int*)(image + rva);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class ByteWriter : CodeWriter
    {
        private readonly MemoryStream bytes = new MemoryStream();
        public override void WriteByte(byte value) => bytes.WriteByte(value);
        internal int Length => (int)bytes.Length;
        internal byte[] ToArray() => bytes.ToArray();
    }

    private struct Snapshot
    {
        internal int Mode, Saved, Cursor, Resource, CallCount, TargetArgument, ModeAtCall, Exit;
        internal ulong Flags, Accumulator;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint allocType, uint protect);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);
}
